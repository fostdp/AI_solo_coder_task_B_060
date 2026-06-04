using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;
using MathNet.Numerics.Statistics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Numerics;
using System.Threading.Channels;
using PumpedStorageMonitoring.Core.Models;
using TorsionalObserver.Models;

namespace TorsionalObserver;

public interface ITorsionalObserver
{
    void AddMeasurementData(int unitId, IEnumerable<MeasurementData> data);
    TorsionalVibrationResult? GetLatestResult(int unitId);
}

public class TorsionalObserverService : BackgroundService, ITorsionalObserver
{
    private readonly IOptions<TorsionalVibrationSettings> _settings;
    private readonly ILogger<TorsionalObserverService> _logger;
    private readonly Channel<(int UnitId, DateTime Timestamp)> _analysisTrigger;
    private readonly Dictionary<int, List<MeasurementData>> _measurementBuffers = new();
    private readonly Dictionary<int, TorsionalVibrationResult> _latestResults = new();
    private readonly Dictionary<int, ObserverState> _observerStates = new();
    private readonly object _lock = new();

    public TorsionalObserverService(
        IOptions<TorsionalVibrationSettings> settings,
        ILogger<TorsionalObserverService> logger)
    {
        _settings = settings;
        _logger = logger;
        _analysisTrigger = Channel.CreateBounded<(int, DateTime)>(new BoundedChannelOptions(100)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    public void AddMeasurementData(int unitId, IEnumerable<MeasurementData> data)
    {
        var relevantData = data.Where(d => IsRelevantPoint(d.PointId) && d.UnitId == unitId).ToList();
        if (relevantData.Count == 0) return;

        bool shouldTrigger = false;
        lock (_lock)
        {
            if (!_measurementBuffers.ContainsKey(unitId))
                _measurementBuffers[unitId] = new List<MeasurementData>();

            _measurementBuffers[unitId].AddRange(relevantData);

            var maxAge = TimeSpan.FromSeconds(_settings.Value.AnalysisWindowSeconds * 2);
            var cutoffTime = DateTime.UtcNow - maxAge;
            _measurementBuffers[unitId] = _measurementBuffers[unitId]
                .Where(d => d.Timestamp >= cutoffTime).ToList();

            var windowData = _measurementBuffers[unitId]
                .Where(d => d.Timestamp >= DateTime.UtcNow.AddSeconds(-_settings.Value.AnalysisWindowSeconds))
                .ToList();

            if (windowData.Count >= 1000)
            {
                shouldTrigger = true;
            }
        }

        if (shouldTrigger)
        {
            _analysisTrigger.Writer.TryWrite((unitId, DateTime.UtcNow));
        }
    }

    public TorsionalVibrationResult? GetLatestResult(int unitId)
    {
        lock (_lock)
        {
            return _latestResults.TryGetValue(unitId, out var result) ? result : null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Torsional Observer background service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var trigger = await _analysisTrigger.Reader.ReadAsync(stoppingToken);
                await ProcessAnalysis(trigger.UnitId, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in torsional observer processing");
                await Task.Delay(1000, stoppingToken);
            }
        }

        _logger.LogInformation("Torsional Observer background service stopped");
    }

    private async Task ProcessAnalysis(int unitId, CancellationToken cancellationToken)
    {
        List<MeasurementData> bufferData;
        lock (_lock)
        {
            bufferData = _measurementBuffers.TryGetValue(unitId, out var b)
                ? new List<MeasurementData>(b) : new();
        }

        if (bufferData.Count < 100)
            return;

        var settings = _settings.Value;
        var windowStart = DateTime.UtcNow.AddSeconds(-settings.AnalysisWindowSeconds);
        var windowData = bufferData.Where(d => d.Timestamp >= windowStart).ToList();

        if (windowData.Count < 500)
            return;

        var speedData = windowData.Where(d => d.PointId == settings.SpeedPointId).OrderBy(d => d.Timestamp).ToList();
        var powerData = windowData.Where(d => d.PointId == settings.PowerPointId).OrderBy(d => d.Timestamp).ToList();
        var voltageData = windowData.Where(d => d.PointId == settings.VoltagePointId).OrderBy(d => d.Timestamp).ToList();
        var currentData = windowData.Where(d => d.PointId == settings.CurrentPointId).OrderBy(d => d.Timestamp).ToList();
        var pfData = windowData.Where(d => d.PointId == settings.PowerFactorPointId).OrderBy(d => d.Timestamp).ToList();

        if (speedData.Count < 100 || powerData.Count < 100)
            return;

        var n = Math.Min(speedData.Count, powerData.Count);
        var speedVals = speedData.Take(n).Select(d => d.Value).ToArray();
        var powerVals = powerData.Take(n).Select(d => d.Value).ToArray();

        var (torqueWaveform, meanTorque) = CalculateTorqueWaveform(speedVals, powerVals, settings);

        var fftSize = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));
        var torqueSpectrum = ComputeFftSpectrum(torqueWaveform, fftSize, settings.SamplingRate);

        var (oscillationAmp, oscillationFreq) = FindDominantOscillation(torqueSpectrum);

        var originalAmp = oscillationAmp;

        var separationResult = AnalyzeElectricalMechanicalSeparation(
            speedData, powerData, voltageData, currentData, pfData, settings, torqueSpectrum);

        var correctedAmp = ApplyElectricalCorrection(oscillationAmp, separationResult, settings);

        var waveformCorrected = ApplyCorrectionToWaveform(torqueWaveform, separationResult, settings);

        var fatigueDamage = CalculateFatigueDamage(correctedAmp, settings);

        var observerState = UpdateObserverState(unitId, speedVals, correctedAmp, settings);

        var result = new TorsionalVibrationResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            OscillationAmplitudeNm = correctedAmp,
            MeanTorqueNm = meanTorque,
            OscillationFrequencyHz = oscillationFreq,
            DampingRatio = EstimateDampingRatio(torqueSpectrum, oscillationFreq),
            OscillationSource = separationResult.Source,
            ElectricalCoherence = separationResult.Coherence,
            SpeedPowerPhaseDiff = separationResult.PhaseDiff,
            PowerFactorVariation = separationResult.PfVariation,
            MechanicalComponentRatio = separationResult.MechanicalRatio,
            OriginalOscillationAmp = originalAmp,
            CorrectedOscillationAmp = correctedAmp,
            FatigueDamageCumulative = fatigueDamage.Cumulative,
            FatigueDamageRatePerHour = fatigueDamage.Rate,
            RemainingUsefulLifeHours = fatigueDamage.RemainingLife,
            LifeConsumptionPercentage = fatigueDamage.ConsumptionPct,
            ExceedsWarning = correctedAmp >= settings.WarningThresholdRatio * settings.RatedTorqueNm,
            ExceedsAlarm = correctedAmp >= settings.AlarmThresholdRatio * settings.RatedTorqueNm,
            ExceedsCritical = correctedAmp >= settings.CriticalThresholdRatio * settings.RatedTorqueNm,
            TorqueWaveform = waveformCorrected.ToList(),
            TimeStampsSec = Enumerable.Range(0, n).Select(i => i / settings.SamplingRate).ToList(),
            SpectrumFreqs = torqueSpectrum.Frequencies.ToList(),
            SpectrumAmps = torqueSpectrum.Amplitudes.ToList(),
            RecommendedAction = GenerateRecommendation(correctedAmp, separationResult.Source, settings)
        };

        lock (_lock)
        {
            _latestResults[unitId] = result;
            _observerStates[unitId] = observerState;
        }
    }

    private static bool IsRelevantPoint(int pointId)
    {
        return pointId is 40 or 42 or 45 or 46 or 47;
    }

    private static (double[] Torque, double Mean) CalculateTorqueWaveform(
        double[] speed, double[] power, TorsionalVibrationSettings settings)
    {
        var n = Math.Min(speed.Length, power.Length);
        var torque = new double[n];
        var meanTorque = 0.0;

        for (int i = 0; i < n; i++)
        {
            var speedRadPerSec = speed[i] * Math.PI / 30;
            torque[i] = speedRadPerSec > 0 ? power[i] * 1e6 / speedRadPerSec : 0;
            meanTorque += torque[i];
        }

        meanTorque /= n;

        for (int i = 0; i < n; i++)
        {
            torque[i] -= meanTorque;
        }

        return (torque, meanTorque);
    }

    private static SpectrumData ComputeFftSpectrum(double[] signal, int fftSize, double samplingRate)
    {
        var complex = new Complex[fftSize];
        var hanning = MathNet.Numerics.Window.Hann(signal.Length);

        for (int i = 0; i < fftSize; i++)
        {
            complex[i] = i < signal.Length ? signal[i] * hanning[i] : Complex.Zero;
        }

        Fourier.Forward(complex, FourierOptions.Matlab);

        var freqs = new double[fftSize / 2];
        var amps = new double[fftSize / 2];

        for (int i = 0; i < fftSize / 2; i++)
        {
            freqs[i] = i * samplingRate / fftSize;
            amps[i] = complex[i].Magnitude / fftSize * 2;
        }

        return new SpectrumData
        {
            Frequencies = freqs,
            Amplitudes = amps,
            SamplingRate = samplingRate,
            SampleCount = signal.Length
        };
    }

    private static (double Amp, double Freq) FindDominantOscillation(SpectrumData spectrum)
    {
        var maxAmp = 0.0;
        var maxFreq = 0.0;

        for (int i = 2; i < spectrum.Amplitudes.Length; i++)
        {
            if (spectrum.Amplitudes[i] > maxAmp && spectrum.Frequencies[i] < 100)
            {
                maxAmp = spectrum.Amplitudes[i];
                maxFreq = spectrum.Frequencies[i];
            }
        }

        return (maxAmp, maxFreq);
    }

    private static ElectricalSeparationResult AnalyzeElectricalMechanicalSeparation(
        List<MeasurementData> speedData, List<MeasurementData> powerData,
        List<MeasurementData> voltageData, List<MeasurementData> currentData,
        List<MeasurementData> pfData, TorsionalVibrationSettings settings, SpectrumData torqueSpectrum)
    {
        var result = new ElectricalSeparationResult();

        if (pfData.Count > 10)
        {
            var pfVals = pfData.Select(d => d.Value).ToArray();
            result.PfVariation = Statistics.StandardDeviation(pfVals);

            if (result.PfVariation > settings.PfVariationThreshold)
            {
                result.Source = OscillationSource.PurelyElectrical;
                result.MechanicalRatio = 0.1;
                return result;
            }
        }

        var n = Math.Min(speedData.Count, powerData.Count);
        if (n >= 10)
        {
            var speedVals = speedData.Take(n).Select(d => d.Value).ToArray();
            var powerVals = powerData.Take(n).Select(d => d.Value).ToArray();

            var speedMean = speedVals.Average();
            var powerMean = powerVals.Average();
            var speedVar = speedVals.Variance();
            var powerVar = powerVals.Variance();

            var cov = 0.0;
            for (int i = 0; i < n; i++)
            {
                cov += (speedVals[i] - speedMean) * (powerVals[i] - powerMean);
            }
            cov /= n;

            result.Coherence = speedVar > 0 && powerVar > 0
                ? Math.Abs(cov) / Math.Sqrt(speedVar * powerVar)
                : 0;

            result.PhaseDiff = CalculatePhaseDifference(speedVals, powerVals, n);

            if (result.Coherence > settings.ElectricalCoherenceThreshold)
            {
                if (Math.Abs(result.PhaseDiff) < settings.PhaseDiffThreshold)
                {
                    result.Source = OscillationSource.PurelyMechanical;
                    result.MechanicalRatio = 1.0;
                }
                else if (Math.Abs(result.PhaseDiff) > 60)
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
        }

        if (voltageData.Count > 10 && result.Source == OscillationSource.Unknown)
        {
            var voltageVals = voltageData.Select(d => d.Value).ToArray();
            var voltageVar = voltageVals.Variance();
            if (voltageVar > 100)
            {
                result.Source = OscillationSource.PurelyElectrical;
                result.MechanicalRatio = 0.2;
            }
        }

        return result;
    }

    private static double CalculatePhaseDifference(double[] signal1, double[] signal2, int length)
    {
        var n = Math.Min(signal1.Length, Math.Min(signal2.Length, length));
        if (n < 4) return 0;

        var fftSize = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));
        var complex1 = new Complex[fftSize];
        var complex2 = new Complex[fftSize];

        for (int i = 0; i < fftSize; i++)
        {
            complex1[i] = i < n ? signal1[i] : Complex.Zero;
            complex2[i] = i < n ? signal2[i] : Complex.Zero;
        }

        Fourier.Forward(complex1);
        Fourier.Forward(complex2);

        var maxIdx = 1;
        var maxMag = 0.0;
        for (int i = 1; i < fftSize / 4; i++)
        {
            var mag = complex1[i].Magnitude;
            if (mag > maxMag)
            {
                maxMag = mag;
                maxIdx = i;
            }
        }

        var phase1 = complex1[maxIdx].Phase;
        var phase2 = complex2[maxIdx].Phase;
        return (phase2 - phase1) * 180.0 / Math.PI;
    }

    private static double ApplyElectricalCorrection(
        double amplitude, ElectricalSeparationResult separation, TorsionalVibrationSettings settings)
    {
        return amplitude * separation.MechanicalRatio;
    }

    private static double[] ApplyCorrectionToWaveform(
        double[] waveform, ElectricalSeparationResult separation, TorsionalVibrationSettings settings)
    {
        var corrected = new double[waveform.Length];
        for (int i = 0; i < waveform.Length; i++)
        {
            corrected[i] = waveform[i] * separation.MechanicalRatio;
        }
        return corrected;
    }

    private static (double Cumulative, double Rate, double RemainingLife, double ConsumptionPct) CalculateFatigueDamage(
        double amplitude, TorsionalVibrationSettings settings)
    {
        var cyclesPerHour = 3600 * 10;
        var stressRatio = amplitude / settings.FatigueLimitNm;
        var damagePerCycle = Math.Pow(stressRatio, 5);
        var damageRate = damagePerCycle * cyclesPerHour;
        var cumulative = damageRate * 0.1;
        var totalLifeHours = 100000.0;
        var consumption = Math.Min(100, cumulative / totalLifeHours * 100);
        var remaining = totalLifeHours * (1 - consumption / 100);

        return (cumulative, damageRate, remaining, consumption);
    }

    private static ObserverState UpdateObserverState(
        int unitId, double[] speed, double torqueAmp, TorsionalVibrationSettings settings)
    {
        return new ObserverState
        {
            EstimatedTorque = torqueAmp,
            EstimatedTwistAngle = torqueAmp / settings.ShaftStiffnessNmPerRad,
            GainMatrix = new[] { 0.5, 0.1 },
            LastUpdate = DateTime.UtcNow
        };
    }

    private static double EstimateDampingRatio(SpectrumData spectrum, double freq)
    {
        return 0.05;
    }

    private static string GenerateRecommendation(
        double amplitude, OscillationSource source, TorsionalVibrationSettings settings)
    {
        var ratio = amplitude / settings.RatedTorqueNm;
        var sourceMsg = source switch
        {
            OscillationSource.PurelyElectrical => "(电气振荡已过滤)",
            OscillationSource.Mixed => "(混合振荡部分过滤)",
            _ => string.Empty
        };

        if (ratio >= settings.CriticalThresholdRatio)
            return $"危急扭振 {sourceMsg}，请立即停机检查";
        if (ratio >= settings.AlarmThresholdRatio)
            return $"严重扭振 {sourceMsg}，建议降低负荷";
        if (ratio >= settings.WarningThresholdRatio)
            return $"扭振预警 {sourceMsg}，建议持续监测";
        return $"扭振正常 {sourceMsg}";
    }

    private class ElectricalSeparationResult
    {
        public OscillationSource Source { get; set; } = OscillationSource.Unknown;
        public double Coherence { get; set; }
        public double PhaseDiff { get; set; }
        public double PfVariation { get; set; }
        public double MechanicalRatio { get; set; } = 1.0;
    }
}
