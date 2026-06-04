using Dapper;
using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;
using MathNet.Numerics.Statistics;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using System.Numerics;

namespace PumpedStorageMonitoring.Services;

public class TorsionalVibrationService
{
    private readonly DatabaseContext _dbContext;
    private readonly IOptions<TorsionalVibrationSettings> _settings;
    private readonly ILogger<TorsionalVibrationService> _logger;
    private readonly Dictionary<int, List<MeasurementData>> _measurementBuffers = new();
    private readonly Dictionary<int, TorsionalVibrationResult> _lastResults = new();
    private readonly Dictionary<int, double> _cumulativeDamage = new();
    private readonly Dictionary<int, DateTime> _lastUpdateTime = new();
    private readonly object _lock = new();

    public TorsionalVibrationService(
        DatabaseContext dbContext,
        IOptions<TorsionalVibrationSettings> settings,
        ILogger<TorsionalVibrationService> logger)
    {
        _dbContext = dbContext;
        _settings = settings;
        _logger = logger;
    }

    public void AddMeasurementData(int unitId, IEnumerable<MeasurementData> data)
    {
        var relevantData = data.Where(d =>
            IsRelevantPoint(d.PointId) && d.UnitId == unitId).ToList();

        if (relevantData.Count == 0) return;

        lock (_lock)
        {
            if (!_measurementBuffers.ContainsKey(unitId))
            {
                _measurementBuffers[unitId] = new List<MeasurementData>();
            }

            _measurementBuffers[unitId].AddRange(relevantData);

            var maxAge = TimeSpan.FromSeconds(_settings.Value.AnalysisWindowSeconds * 2);
            var cutoffTime = DateTime.UtcNow - maxAge;
            _measurementBuffers[unitId] = _measurementBuffers[unitId]
                .Where(d => d.Timestamp >= cutoffTime)
                .ToList();
        }
    }

    private static bool IsRelevantPoint(int pointId)
    {
        return IsSpeedOrPowerPoint(pointId) || IsElectricalPoint(pointId);
    }

    private static bool IsElectricalPoint(int pointId)
    {
        return pointId >= 45 && pointId <= 47;
    }

    public async Task<TorsionalVibrationResult> AnalyzeTorsionalVibration(int unitId)
    {
        var settings = _settings.Value;

        List<MeasurementData> bufferData;
        lock (_lock)
        {
            bufferData = _measurementBuffers.TryGetValue(unitId, out var buffer)
                ? new List<MeasurementData>(buffer)
                : new List<MeasurementData>();
        }

        if (bufferData.Count < 10)
        {
            return new TorsionalVibrationResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                Status = PointStatus.Normal,
                LifeConsumptionPercent = 0,
                EstimatedRemainingLifeHours = 100000
            };
        }

        var windowStart = DateTime.UtcNow.AddSeconds(-settings.AnalysisWindowSeconds);
        var analysisData = bufferData
            .Where(d => d.Timestamp >= windowStart)
            .OrderBy(d => d.Timestamp)
            .ToList();

        if (analysisData.Count < 20)
        {
            return new TorsionalVibrationResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                Status = PointStatus.Normal,
                LifeConsumptionPercent = 0,
                EstimatedRemainingLifeHours = 100000
            };
        }

        var speedData = analysisData
            .Where(d => IsSpeedPoint(d.PointId))
            .OrderBy(d => d.Timestamp)
            .ToList();

        var powerData = analysisData
            .Where(d => IsPowerPoint(d.PointId))
            .OrderBy(d => d.Timestamp)
            .ToList();

        var voltageData = analysisData
            .Where(d => d.PointId == settings.VoltagePointId)
            .OrderBy(d => d.Timestamp)
            .ToList();

        var currentData = analysisData
            .Where(d => d.PointId == settings.CurrentPointId)
            .OrderBy(d => d.Timestamp)
            .ToList();

        var pfData = analysisData
            .Where(d => d.PointId == settings.PowerFactorPointId)
            .OrderBy(d => d.Timestamp)
            .ToList();

        if (speedData.Count < 10 || powerData.Count < 10)
        {
            return new TorsionalVibrationResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                Status = PointStatus.Normal,
                LifeConsumptionPercent = 0,
                EstimatedRemainingLifeHours = 100000
            };
        }

        var torqueWaveform = CalculateTorqueWaveform(speedData, powerData, settings);
        var virtualShaftMeasurements = GenerateVirtualShaftMeasurements(unitId, torqueWaveform);

        var fftResult = CalculateTorqueSpectrum(torqueWaveform);

        var maxAmp = fftResult.Amplitudes.Max();
        var maxFreqIndex = fftResult.Amplitudes.IndexOf(maxAmp);
        var dominantFreq = fftResult.Frequencies[maxFreqIndex];

        var torqueRms = Math.Sqrt(torqueWaveform.Torques.Sum(t => t * t) / torqueWaveform.Torques.Count);
        var originalOscillationAmp = torqueWaveform.Torques.Max() - torqueWaveform.Torques.Min();

        var electricalAnalysis = AnalyzeElectricalMechanicalSeparation(
            speedData, powerData, voltageData, currentData, pfData, settings, fftResult);

        var correctedOscillationAmp = ApplyElectricalCorrection(
            originalOscillationAmp, electricalAnalysis.Source, settings);

        var torqueOscillationAmp = correctedOscillationAmp;

        var instantaneousTorque = torqueWaveform.Torques.Last();
        var shaftTwistAngle = instantaneousTorque / settings.ShaftStiffness * 180.0 / Math.PI;
        var vibrationEnergy = 0.5 * settings.ShaftStiffness * Math.Pow(shaftTwistAngle * Math.PI / 180.0, 2);

        var torqueRatio = torqueOscillationAmp / (settings.FatigueLimitTorque * 2);

        PointStatus status;
        if (torqueRatio >= settings.AlarmTorqueRatio)
            status = PointStatus.Alarm;
        else if (torqueRatio >= settings.WarningTorqueRatio)
            status = PointStatus.Warning;
        else
            status = PointStatus.Normal;

        var fatigueDamage = CalculateFatigueDamage(
            ApplyCorrectionToWaveform(torqueWaveform.Torques, correctedOscillationAmp, originalOscillationAmp),
            settings);

        lock (_lock)
        {
            if (!_cumulativeDamage.ContainsKey(unitId))
            {
                _cumulativeDamage[unitId] = 0;
                _lastUpdateTime[unitId] = DateTime.UtcNow;
            }

            _cumulativeDamage[unitId] += fatigueDamage;
        }

        double lifeConsumptionPercent, remainingLifeHours;
        string recommendedAction;

        lock (_lock)
        {
            lifeConsumptionPercent = Math.Min(100, _cumulativeDamage[unitId] / settings.DesignLifeCycles * 100);
            remainingLifeHours = CalculateRemainingLife(unitId, settings);
        }

        recommendedAction = GenerateRecommendation(status, torqueRatio, lifeConsumptionPercent);

        var dampingRatio = EstimateDampingRatio(torqueWaveform);
        var naturalFreq = CalculateNaturalFrequency(settings);

        var result = new TorsionalVibrationResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            InstantaneousTorque = instantaneousTorque,
            TorqueOscillationAmplitude = torqueOscillationAmp,
            TorqueOscillationFreq = dominantFreq,
            ShaftTwistAngle = shaftTwistAngle,
            VibrationEnergy = vibrationEnergy,
            TorqueRatio = torqueRatio,
            Status = status,
            FatigueDamageAccumulated = _cumulativeDamage.TryGetValue(unitId, out var dmg) ? dmg : 0,
            LifeConsumptionPercent = lifeConsumptionPercent,
            EstimatedRemainingLifeHours = remainingLifeHours,
            ObservedNaturalFreq = naturalFreq,
            DampingRatioEstimated = dampingRatio,
            OscillationSource = electricalAnalysis.Source,
            ElectricalCoherence = electricalAnalysis.Coherence,
            SpeedPowerPhaseDiff = electricalAnalysis.PhaseDiff,
            PowerFactorVariation = electricalAnalysis.PfVariation,
            MechanicalComponentRatio = electricalAnalysis.MechanicalRatio,
            OriginalOscillationAmp = originalOscillationAmp,
            CorrectedOscillationAmp = correctedOscillationAmp,
            TorqueWaveformTimes = torqueWaveform.Times,
            TorqueWaveformValues = torqueWaveform.Torques,
            SpectrumFreqs = fftResult.Frequencies,
            SpectrumAmps = fftResult.Amplitudes,
            RecommendedAction = recommendedAction
        };

        lock (_lock)
        {
            _lastResults[unitId] = result;
            _lastUpdateTime[unitId] = DateTime.UtcNow;
        }

        await SaveResult(result);

        return result;
    }

    private static (List<double> Times, List<double> Torques) CalculateTorqueWaveform(
        List<MeasurementData> speedData, List<MeasurementData> powerData,
        TorsionalVibrationSettings settings)
    {
        var times = new List<double>();
        var torques = new List<double>();

        var startTime = speedData.First().Timestamp;
        var endTime = speedData.Last().Timestamp;

        var speedValues = speedData.Select(d => d.Value).ToArray();
        var powerValues = powerData.Select(d => d.Value).ToArray();

        var meanSpeed = speedValues.Mean();
        var meanPower = powerValues.Mean();

        var meanTorque = meanPower > 0 && meanSpeed > 0
            ? meanPower * 1e6 * 60 / (2 * Math.PI * meanSpeed)
            : settings.NominalTorque;

        var speedFluctuations = speedValues.Select(v => v - meanSpeed).ToArray();
        var powerFluctuations = powerValues.Select(v => v - meanPower).ToArray();

        for (int i = 0; i < Math.Min(speedFluctuations.Length, powerFluctuations.Length); i++)
        {
            var time = (speedData[i].Timestamp - startTime).TotalSeconds;
            times.Add(time);

            var torqueFromPower = powerFluctuations[i] * 1e6 * 60 / (2 * Math.PI * meanSpeed);
            var torqueFromInertia = (settings.InertiaGenerator + settings.InertiaTurbine) *
                                  (speedFluctuations[i] * 2 * Math.PI / 60) * 10;

            var oscillatingTorque = torqueFromPower * 0.7 + torqueFromInertia * 0.3;

            torques.Add(meanTorque + oscillatingTorque);
        }

        return (times, torques);
    }

    private static SpectrumData CalculateTorqueSpectrum((List<double> Times, List<double> Torques) waveform)
    {
        var torques = waveform.Torques.ToArray();
        var n = torques.Length;

        if (n < 4)
        {
            return new SpectrumData
            {
                Frequencies = new List<double>(),
                Amplitudes = new List<double>(),
                DominantFrequency = 0,
                DominantAmplitude = 0
            };
        }

        var nextPowerOfTwo = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));
        var padded = new double[nextPowerOfTwo];
        Array.Copy(torques, padded, n);

        var mean = padded.Mean();
        for (int i = 0; i < padded.Length; i++)
        {
            padded[i] -= mean;
        }

        var hannWindow = Window.Hann(padded.Length);
        for (int i = 0; i < padded.Length; i++)
        {
            padded[i] *= hannWindow[i];
        }

        var complexData = padded.Select(v => new Complex(v, 0)).ToArray();
        Fourier.Forward(complexData, FourierOptions.NoScaling);

        var timeSpan = waveform.Times.Last() - waveform.Times.First();
        var samplingRate = n / timeSpan;

        var frequencies = new List<double>();
        var amplitudes = new List<double>();

        for (int i = 0; i < nextPowerOfTwo / 2; i++)
        {
            var freq = i * samplingRate / nextPowerOfTwo;
            var amp = complexData[i].Magnitude / nextPowerOfTwo * 2;

            frequencies.Add(freq);
            amplitudes.Add(amp);
        }

        var maxAmpIndex = amplitudes.IndexOf(amplitudes.Max());

        return new SpectrumData
        {
            Frequencies = frequencies,
            Amplitudes = amplitudes,
            DominantFrequency = frequencies[maxAmpIndex],
            DominantAmplitude = amplitudes[maxAmpIndex]
        };
    }

    private static double CalculateFatigueDamage(List<double> torques, TorsionalVibrationSettings settings)
    {
        var stressAmplitudes = new List<double>();

        for (int i = 1; i < torques.Count; i++)
        {
            var stress = (torques[i] - torques[i - 1]) / 2;
            if (Math.Abs(stress) > settings.FatigueLimitTorque * 0.3)
            {
                stressAmplitudes.Add(Math.Abs(stress));
            }
        }

        if (stressAmplitudes.Count == 0) return 0;

        var totalDamage = 0.0;

        foreach (var stress in stressAmplitudes)
        {
            if (stress >= settings.FatigueLimitTorque)
            {
                var cyclesToFailure = settings.FatigueStrengthCoefficient /
                                     Math.Pow(stress, settings.FatigueExponent);
                totalDamage += 1.0 / Math.Max(1, cyclesToFailure);
            }
        }

        return totalDamage * stressAmplitudes.Count / torques.Count;
    }

    private double CalculateRemainingLife(int unitId, TorsionalVibrationSettings settings)
    {
        lock (_lock)
        {
            if (!_cumulativeDamage.TryGetValue(unitId, out var damage) ||
                !_lastUpdateTime.TryGetValue(unitId, out var lastUpdate))
            {
                return 100000;
            }

            var elapsedHours = (DateTime.UtcNow - lastUpdate).TotalHours;
            if (elapsedHours < 0.1) return 100000;

            var damageRate = damage / Math.Max(1, elapsedHours);
            var remainingDamage = settings.DesignLifeCycles - damage;

            if (remainingDamage <= 0) return 0;

            return remainingDamage / damageRate;
        }
    }

    private static string GenerateRecommendation(PointStatus status, double torqueRatio, double lifeConsumption)
    {
        if (lifeConsumption > 80)
        {
            return "紧急：轴系寿命损耗严重，建议立即停机进行全面检查和寿命评估";
        }
        if (lifeConsumption > 50)
        {
            return "严重：轴系寿命损耗过半，建议缩短检修周期，加强监测";
        }

        return status switch
        {
            PointStatus.Alarm => "严重：扭振幅值超过疲劳极限，建议立即减负荷30%以上",
            PointStatus.Warning => "注意：扭振幅值接近预警值，建议优化运行工况，避免共振区",
            _ => "正常：轴系扭振在允许范围内"
        };
    }

    private static double EstimateDampingRatio((List<double> Times, List<double> Torques) waveform)
    {
        var torques = waveform.Torques.ToArray();
        var mean = torques.Mean();
        var detrended = torques.Select(t => t - mean).ToArray();

        var peaks = new List<double>();
        for (int i = 1; i < detrended.Length - 1; i++)
        {
            if (detrended[i] > detrended[i - 1] && detrended[i] > detrended[i + 1])
            {
                peaks.Add(Math.Abs(detrended[i]));
            }
        }

        if (peaks.Count < 3) return 0.05;

        var dampingRatios = new List<double>();
        for (int i = 0; i < peaks.Count - 1; i++)
        {
            if (peaks[i + 1] > 0 && peaks[i] > 0)
            {
                var ratio = peaks[i] / peaks[i + 1];
                if (ratio > 1)
                {
                    var zeta = Math.Log(ratio) / Math.Sqrt(4 * Math.PI * Math.PI + Math.Log(ratio) * Math.Log(ratio));
                    dampingRatios.Add(zeta);
                }
            }
        }

        return dampingRatios.Count > 0 ? dampingRatios.Average() : 0.05;
    }

    private static double CalculateNaturalFrequency(TorsionalVibrationSettings settings)
    {
        var totalInertia = settings.InertiaGenerator + settings.InertiaTurbine;
        var equivalentInertia = (settings.InertiaGenerator * settings.InertiaTurbine) / totalInertia;
        return Math.Sqrt(settings.ShaftStiffness / equivalentInertia) / (2 * Math.PI);
    }

    private static List<VirtualShaftMeasurement> GenerateVirtualShaftMeasurements(
        int unitId, (List<double> Times, List<double> Torques) waveform)
    {
        var measurements = new List<VirtualShaftMeasurement>();
        var startTime = DateTime.UtcNow.AddSeconds(-waveform.Times.Last());

        for (int i = 0; i < waveform.Times.Count; i++)
        {
            measurements.Add(new VirtualShaftMeasurement
            {
                UnitId = unitId,
                Timestamp = startTime.AddSeconds(waveform.Times[i]),
                EstimatedTorque = waveform.Torques[i],
                EstimatedTwist = 0,
                EstimatedShearStress = 0,
                PowerOscillation = 0,
                SpeedOscillation = 0
            });
        }

        return measurements;
    }

    private static bool IsSpeedOrPowerPoint(int pointId)
    {
        return IsSpeedPoint(pointId) || IsPowerPoint(pointId);
    }

    private static bool IsSpeedPoint(int pointId)
    {
        return pointId == 40 || pointId == 41;
    }

    private static bool IsPowerPoint(int pointId)
    {
        return pointId == 42 || pointId == 43;
    }

    private async Task SaveResult(TorsionalVibrationResult result)
    {
        try
        {
            using var connection = _dbContext.CreateConnection();
            await connection.ExecuteAsync(@"
                INSERT INTO torsional_vibration_results (
                    unit_id, analysis_time, instantaneous_torque, torque_oscillation_amplitude,
                    torque_oscillation_freq, shaft_twist_angle, vibration_energy,
                    torque_ratio, status, fatigue_damage_accumulated,
                    life_consumption_percent, estimated_remaining_life_hours,
                    observed_natural_freq, damping_ratio_estimated, recommended_action
                ) VALUES (
                    @UnitId, @AnalysisTime, @InstantaneousTorque, @TorqueOscillationAmplitude,
                    @TorqueOscillationFreq, @ShaftTwistAngle, @VibrationEnergy,
                    @TorqueRatio, @Status, @FatigueDamageAccumulated,
                    @LifeConsumptionPercent, @EstimatedRemainingLifeHours,
                    @ObservedNaturalFreq, @DampingRatioEstimated, @RecommendedAction
                )", result);

            Telemetry.TorsionalAnalyses.Add(1,
                new KeyValuePair<string, object?>("status", result.Status.ToString()));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save torsional vibration result for unit {UnitId}", result.UnitId);
        }
    }

    public TorsionalVibrationResult? GetLastResult(int unitId)
    {
        lock (_lock)
        {
            return _lastResults.TryGetValue(unitId, out var result) ? result : null;
        }
    }

    public ShaftLifePrediction GetLifePrediction(int unitId)
    {
        var result = GetLastResult(unitId);
        var settings = _settings.Value;

        double cumulativeDamage;
        lock (_lock)
        {
            cumulativeDamage = _cumulativeDamage.TryGetValue(unitId, out var dmg) ? dmg : 0;
        }

        var lifeConsumption = cumulativeDamage / settings.DesignLifeCycles * 100;
        var remainingHours = result?.EstimatedRemainingLifeHours ?? 100000;
        var remainingYears = remainingHours / (365 * 24);

        string riskLevel;
        if (lifeConsumption > 80) riskLevel = "极高风险";
        else if (lifeConsumption > 50) riskLevel = "高风险";
        else if (lifeConsumption > 20) riskLevel = "中风险";
        else riskLevel = "低风险";

        return new ShaftLifePrediction
        {
            UnitId = unitId,
            PredictionTime = DateTime.UtcNow,
            TotalDamageRatio = cumulativeDamage,
            LifeConsumptionPercent = lifeConsumption,
            RemainingLifeHours = remainingHours,
            RemainingLifeYears = remainingYears,
            CriticalCycleCount = settings.DesignLifeCycles,
            FatigueSafetyFactor = Math.Max(0, 100 - lifeConsumption) / 100 * 1.5,
            RiskLevel = riskLevel
        };
    }

    public async Task<List<TorsionalVibrationResult>> GetHistory(int unitId, int limit = 100)
    {
        using var connection = _dbContext.CreateConnection();
        var results = await connection.QueryAsync<TorsionalVibrationResult>(@"
            SELECT * FROM torsional_vibration_results
            WHERE unit_id = @UnitId
            ORDER BY analysis_time DESC
            LIMIT @Limit",
            new { UnitId = unitId, Limit = limit });
        return results.ToList();
    }

    public Dictionary<int, double> GetCumulativeDamage()
    {
        lock (_lock)
        {
            return new Dictionary<int, double>(_cumulativeDamage);
        }
    }

    public void ResetCumulativeDamage(int unitId)
    {
        lock (_lock)
        {
            _cumulativeDamage[unitId] = 0;
            _lastUpdateTime[unitId] = DateTime.UtcNow;
        }
    }

    private class ElectricalSeparationResult
    {
        public OscillationSource Source { get; set; }
        public double Coherence { get; set; }
        public double PhaseDiff { get; set; }
        public double PfVariation { get; set; }
        public double MechanicalRatio { get; set; }
    }

    private static ElectricalSeparationResult AnalyzeElectricalMechanicalSeparation(
        List<MeasurementData> speedData, List<MeasurementData> powerData,
        List<MeasurementData> voltageData, List<MeasurementData> currentData,
        List<MeasurementData> pfData, TorsionalVibrationSettings settings,
        SpectrumData torqueSpectrum)
    {
        var result = new ElectricalSeparationResult
        {
            Source = OscillationSource.Unknown,
            Coherence = 0,
            PhaseDiff = 0,
            PfVariation = 0,
            MechanicalRatio = 1.0
        };

        if (voltageData.Count < 5 || currentData.Count < 5 || pfData.Count < 5)
        {
            result.Source = OscillationSource.PurelyMechanical;
            return result;
        }

        var pfValues = pfData.Select(d => d.Value).Where(v => v > 0 && v <= 1).ToList();
        if (pfValues.Count >= 5)
        {
            var pfStdDev = pfValues.StandardDeviation();
            result.PfVariation = pfStdDev;

            if (pfStdDev > settings.PfVariationThreshold)
            {
                result.Source = OscillationSource.PurelyElectrical;
                result.MechanicalRatio = 0.1;
                result.PhaseDiff = 90;
                return result;
            }
        }

        var alignedCount = Math.Min(speedData.Count, powerData.Count);
        if (alignedCount >= 10)
        {
            var speedVals = speedData.Take(alignedCount).Select(d => d.Value).ToArray();
            var powerVals = powerData.Take(alignedCount).Select(d => d.Value).ToArray();

            var speedMean = speedVals.Average();
            var powerMean = powerVals.Average();

            var cov = 0.0;
            var speedVar = 0.0;
            var powerVar = 0.0;
            for (int i = 0; i < alignedCount; i++)
            {
                var speedDev = speedVals[i] - speedMean;
                var powerDev = powerVals[i] - powerMean;
                cov += speedDev * powerDev;
                speedVar += speedDev * speedDev;
                powerVar += powerDev * powerDev;
            }

            var coherence = speedVar > 0 && powerVar > 0
                ? Math.Abs(cov) / Math.Sqrt(speedVar * powerVar)
                : 0;
            result.Coherence = coherence;

            var phaseDiff = CalculatePhaseDifference(speedVals, powerVals, alignedCount);
            result.PhaseDiff = phaseDiff;

            if (coherence > settings.ElectricalCoherenceThreshold)
            {
                if (Math.Abs(phaseDiff) < settings.PhaseDiffThreshold)
                {
                    result.Source = OscillationSource.PurelyMechanical;
                    result.MechanicalRatio = 1.0;
                }
                else if (Math.Abs(phaseDiff) > 60)
                {
                    result.Source = OscillationSource.PurelyElectrical;
                    result.MechanicalRatio = settings.ElectricalAttenuationFactor;
                }
                else
                {
                    result.Source = OscillationSource.Mixed;
                    result.MechanicalRatio = settings.MixedAttenuationFactor;
                }
            }
            else
            {
                result.Source = OscillationSource.PurelyMechanical;
                result.MechanicalRatio = 1.0;
            }
        }

        if (voltageData.Count >= 10)
        {
            var voltageStdDev = voltageData.Select(d => d.Value).StandardDeviation();
            var voltageMean = voltageData.Select(d => d.Value).Average();
            var voltageCv = voltageMean > 0 ? voltageStdDev / voltageMean : 0;

            if (voltageCv > 0.03 && result.Source == OscillationSource.PurelyMechanical)
            {
                result.Source = OscillationSource.Mixed;
                result.MechanicalRatio = settings.MixedAttenuationFactor;
            }
        }

        return result;
    }

    private static double CalculatePhaseDifference(double[] signal1, double[] signal2, int length)
    {
        if (length < 4) return 0;

        var n = 1;
        while (n < length) n <<= 1;

        var complex1 = new Complex[n];
        var complex2 = new Complex[n];

        for (var i = 0; i < length; i++)
        {
            complex1[i] = new Complex(signal1[i] - signal1.Average(), 0);
            complex2[i] = new Complex(signal2[i] - signal2.Average(), 0);
        }

        Fourier.Forward(complex1);
        Fourier.Forward(complex2);

        var maxIdx = 1;
        var maxMag = 0.0;
        for (var i = 1; i < n / 2; i++)
        {
            var mag = (complex1[i] * Complex.Conjugate(complex2[i])).Magnitude;
            if (mag > maxMag)
            {
                maxMag = mag;
                maxIdx = i;
            }
        }

        var phase1 = complex1[maxIdx].Phase;
        var phase2 = complex2[maxIdx].Phase;
        var phaseDiff = (phase2 - phase1) * 180.0 / Math.PI;

        if (phaseDiff > 180) phaseDiff -= 360;
        if (phaseDiff < -180) phaseDiff += 360;

        return phaseDiff;
    }

    private static double ApplyElectricalCorrection(
        double originalAmplitude, OscillationSource source,
        TorsionalVibrationSettings settings)
    {
        return source switch
        {
            OscillationSource.PurelyElectrical => originalAmplitude * settings.ElectricalAttenuationFactor,
            OscillationSource.Mixed => originalAmplitude * settings.MixedAttenuationFactor,
            _ => originalAmplitude
        };
    }

    private static List<double> ApplyCorrectionToWaveform(
        List<double> torques, double correctedAmp, double originalAmp)
    {
        if (originalAmp <= 0) return torques;

        var correctionRatio = correctedAmp / originalAmp;
        if (Math.Abs(correctionRatio - 1.0) < 0.01) return torques;

        var meanTorque = torques.Average();
        var corrected = new List<double>(torques.Count);

        foreach (var t in torques)
        {
            var deviation = t - meanTorque;
            corrected.Add(meanTorque + deviation * correctionRatio);
        }

        return corrected;
    }
}
