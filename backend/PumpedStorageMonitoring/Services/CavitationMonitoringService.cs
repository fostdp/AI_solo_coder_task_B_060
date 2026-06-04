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

public class CavitationMonitoringService
{
    private readonly DatabaseContext _dbContext;
    private readonly IOptions<CavitationSettings> _settings;
    private readonly ILogger<CavitationMonitoringService> _logger;
    private readonly Dictionary<int, List<MeasurementData>> _pressureBuffers = new();
    private readonly Dictionary<int, List<MeasurementData>> _operatingBuffers = new();
    private readonly Dictionary<int, CavitationMonitoringResult> _lastResults = new();
    private readonly object _lock = new();

    public CavitationMonitoringService(
        DatabaseContext dbContext,
        IOptions<CavitationSettings> settings,
        ILogger<CavitationMonitoringService> logger)
    {
        _dbContext = dbContext;
        _settings = settings;
        _logger = logger;
    }

    public void AddPressureData(int unitId, IEnumerable<MeasurementData> data)
    {
        var pressureData = data.Where(d =>
            IsPressurePoint(d.PointId) && d.UnitId == unitId).ToList();

        var operatingData = data.Where(d =>
            IsOperatingPoint(d.PointId) && d.UnitId == unitId).ToList();

        lock (_lock)
        {
            if (pressureData.Count > 0)
            {
                if (!_pressureBuffers.ContainsKey(unitId))
                {
                    _pressureBuffers[unitId] = new List<MeasurementData>();
                }

                _pressureBuffers[unitId].AddRange(pressureData);

                var maxAge = TimeSpan.FromSeconds(_settings.Value.AnalysisWindowSeconds * 2);
                var cutoffTime = DateTime.UtcNow - maxAge;
                _pressureBuffers[unitId] = _pressureBuffers[unitId]
                    .Where(d => d.Timestamp >= cutoffTime)
                    .ToList();
            }

            if (operatingData.Count > 0)
            {
                if (!_operatingBuffers.ContainsKey(unitId))
                {
                    _operatingBuffers[unitId] = new List<MeasurementData>();
                }

                _operatingBuffers[unitId].AddRange(operatingData);

                var maxAge = TimeSpan.FromMinutes(5);
                var cutoffTime = DateTime.UtcNow - maxAge;
                _operatingBuffers[unitId] = _operatingBuffers[unitId]
                    .Where(d => d.Timestamp >= cutoffTime)
                    .ToList();
            }
        }
    }

    public async Task<CavitationMonitoringResult> AnalyzeCavitation(int unitId)
    {
        var settings = _settings.Value;

        List<MeasurementData> bufferData;
        lock (_lock)
        {
            bufferData = _pressureBuffers.TryGetValue(unitId, out var buffer)
                ? new List<MeasurementData>(buffer)
                : new List<MeasurementData>();
        }

        if (bufferData.Count < 10)
        {
            return new CavitationMonitoringResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                IntensityLevel = CavitationIntensityLevel.None,
                ExceedsThreshold = false
            };
        }

        var windowStart = DateTime.UtcNow.AddSeconds(-settings.AnalysisWindowSeconds);
        var analysisData = bufferData
            .Where(d => d.Timestamp >= windowStart)
            .OrderBy(d => d.Timestamp)
            .ToList();

        if (analysisData.Count < 20)
        {
            return new CavitationMonitoringResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                IntensityLevel = CavitationIntensityLevel.None,
                ExceedsThreshold = false
            };
        }

        var spiralCaseData = analysisData
            .Where(d => IsSpiralCasePressurePoint(d.PointId))
            .OrderBy(d => d.Timestamp)
            .ToList();

        var draftTubeData = analysisData
            .Where(d => IsDraftTubePressurePoint(d.PointId))
            .OrderBy(d => d.Timestamp)
            .ToList();

        if (spiralCaseData.Count < 10 || draftTubeData.Count < 10)
        {
            return new CavitationMonitoringResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                IntensityLevel = CavitationIntensityLevel.None,
                ExceedsThreshold = false
            };
        }

        var timeSpan = analysisData.Last().Timestamp - analysisData.First().Timestamp;
        var samplingRate = analysisData.Count / timeSpan.TotalSeconds;

        var scValues = spiralCaseData.Select(d => (d.Timestamp, d.Value)).ToList();
        var dtValues = draftTubeData.Select(d => (d.Timestamp, d.Value)).ToList();

        var scSpectrum = CalculateFFT(scValues);
        var dtSpectrum = CalculateFFT(dtValues);

        var operatingZone = DetermineOperatingZone(unitId, settings);
        var (vortexRopeFreq, vortexRopeAmp) = DetectVortexRope(dtSpectrum, settings);

        var (adaptiveStart, adaptiveEnd) = CalculateAdaptiveBand(
            settings, operatingZone, vortexRopeFreq);

        var highFreqEnergy = CalculateBandEnergy(dtSpectrum,
            adaptiveStart, adaptiveEnd, samplingRate);

        var baseFreqIndex = FindDominantFrequencyIndex(scSpectrum, 1.0, 20.0, samplingRate);
        var modulationIndex = baseFreqIndex >= 0
            ? CalculateModulationIndex(dtSpectrum, baseFreqIndex, settings.CavitationCharacteristicFreqHz)
            : 0.0;

        var demodulatedSpectrum = PerformDemodulation(dtValues, settings.CavitationCharacteristicFreqHz,
            adaptiveStart, adaptiveEnd);

        var cavitationToVortexRatio = CalculateCavitationVortexRatio(
            dtSpectrum, vortexRopeFreq, adaptiveStart, adaptiveEnd, samplingRate);

        var rawCavitationIntensity = highFreqEnergy * 0.5 + modulationIndex * 0.5;
        var cavitationIntensity = ApplyVortexCorrection(
            rawCavitationIntensity, cavitationToVortexRatio, operatingZone, settings);

        var detectedPattern = ClassifyVortexPattern(
            vortexRopeAmp, cavitationIntensity, cavitationToVortexRatio, settings);

        var intensityLevel = DetermineIntensityLevel(cavitationIntensity, settings);

        var exceedsThreshold = intensityLevel >= CavitationIntensityLevel.Moderate;

        var recommendedAction = GenerateRecommendation(
            intensityLevel, cavitationIntensity, detectedPattern, operatingZone);
        var suggestedLoadReduction = CalculateSuggestedLoadReduction(
            intensityLevel, operatingZone);

        var result = new CavitationMonitoringResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            HighFrequencyEnergy = highFreqEnergy,
            ModulationIndex = modulationIndex,
            CavitationCharacteristicFreq = settings.CavitationCharacteristicFreqHz,
            CavitationIntensity = cavitationIntensity,
            IntensityLevel = intensityLevel,
            VortexRopeFreq = vortexRopeFreq,
            VortexRopeAmplitude = vortexRopeAmp,
            OperatingZone = operatingZone,
            DetectedPattern = detectedPattern,
            AdaptiveBandStartHz = adaptiveStart,
            AdaptiveBandEndHz = adaptiveEnd,
            CavitationToVortexRatio = cavitationToVortexRatio,
            DemodulatedAmplitude = demodulatedSpectrum.DominantAmplitude,
            BasePressureRms = dtSpectrum.Amplitudes.Sum() / dtSpectrum.Amplitudes.Count,
            HighFreqRms = highFreqEnergy,
            ExceedsThreshold = exceedsThreshold,
            RecommendedAction = recommendedAction,
            SuggestedLoadReduction = suggestedLoadReduction,
            DemodulatedSpectrumFreqs = demodulatedSpectrum.Frequencies,
            DemodulatedSpectrumAmps = demodulatedSpectrum.Amplitudes
        };

        lock (_lock)
        {
            _lastResults[unitId] = result;
        }

        await SaveResult(result);

        return result;
    }

    private static SpectrumData CalculateFFT(List<(DateTime Timestamp, double Value)> data)
    {
        if (data.Count < 2)
        {
            return new SpectrumData
            {
                Frequencies = new List<double>(),
                Amplitudes = new List<double>(),
                DominantFrequency = 0,
                DominantAmplitude = 0
            };
        }

        var values = data.Select(d => d.Value).ToArray();
        var n = values.Length;
        var nextPowerOfTwo = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));

        var paddedValues = new double[nextPowerOfTwo];
        Array.Copy(values, paddedValues, n);

        var mean = paddedValues.Mean();
        for (int i = 0; i < paddedValues.Length; i++)
        {
            paddedValues[i] -= mean;
        }

        var hannWindow = Window.Hann(paddedValues.Length);
        for (int i = 0; i < paddedValues.Length; i++)
        {
            paddedValues[i] *= hannWindow[i];
        }

        var complexData = paddedValues.Select(v => new Complex(v, 0)).ToArray();
        Fourier.Forward(complexData, FourierOptions.NoScaling);

        var timeSpan = data.Last().Timestamp - data.First().Timestamp;
        var samplingRate = n / timeSpan.TotalSeconds;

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

    private static double CalculateBandEnergy(SpectrumData spectrum, double startFreq, double endFreq, double samplingRate)
    {
        var totalEnergy = 0.0;
        var count = 0;

        for (int i = 0; i < spectrum.Frequencies.Count; i++)
        {
            if (spectrum.Frequencies[i] >= startFreq && spectrum.Frequencies[i] <= endFreq)
            {
                totalEnergy += spectrum.Amplitudes[i] * spectrum.Amplitudes[i];
                count++;
            }
        }

        return count > 0 ? Math.Sqrt(totalEnergy / count) : 0.0;
    }

    private static int FindDominantFrequencyIndex(SpectrumData spectrum, double minFreq, double maxFreq, double samplingRate)
    {
        var maxAmp = 0.0;
        var maxIndex = -1;

        for (int i = 0; i < spectrum.Frequencies.Count; i++)
        {
            if (spectrum.Frequencies[i] >= minFreq && spectrum.Frequencies[i] <= maxFreq)
            {
                if (spectrum.Amplitudes[i] > maxAmp)
                {
                    maxAmp = spectrum.Amplitudes[i];
                    maxIndex = i;
                }
            }
        }

        return maxIndex;
    }

    private static double CalculateModulationIndex(SpectrumData spectrum, int baseFreqIndex, double carrierFreq)
    {
        if (baseFreqIndex < 0 || baseFreqIndex >= spectrum.Frequencies.Count)
            return 0.0;

        var baseFreq = spectrum.Frequencies[baseFreqIndex];
        var baseAmp = spectrum.Amplitudes[baseFreqIndex];

        if (baseAmp < 0.0001) return 0.0;

        var sidebandIndices = new List<int>();
        for (int i = 0; i < spectrum.Frequencies.Count; i++)
        {
            var freqDiff = Math.Abs(spectrum.Frequencies[i] - (carrierFreq + baseFreq));
            if (freqDiff < 2.0)
            {
                sidebandIndices.Add(i);
            }
        }

        if (sidebandIndices.Count == 0) return 0.0;

        var sidebandAmp = sidebandIndices.Max(i => spectrum.Amplitudes[i]);
        return sidebandAmp / baseAmp;
    }

    private static SpectrumData PerformDemodulation(List<(DateTime Timestamp, double Value)> data,
        double carrierFreq, double lowCut, double highCut)
    {
        var values = data.Select(d => d.Value).ToArray();
        var mean = values.Mean();
        var detrended = values.Select(v => v - mean).ToArray();

        var timeSpan = data.Last().Timestamp - data.First().Timestamp;
        var samplingRate = data.Count / timeSpan.TotalSeconds;

        var analyticSignal = HilbertTransform(detrended);

        var envelope = analyticSignal.Select(c => c.Magnitude).ToArray();

        var n = envelope.Length;
        var nextPowerOfTwo = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));
        var padded = new double[nextPowerOfTwo];
        Array.Copy(envelope, padded, n);

        var hannWindow = Window.Hann(padded.Length);
        for (int i = 0; i < padded.Length; i++)
        {
            padded[i] *= hannWindow[i];
        }

        var complexData = padded.Select(v => new Complex(v, 0)).ToArray();
        Fourier.Forward(complexData, FourierOptions.NoScaling);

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

    private static Complex[] HilbertTransform(double[] signal)
    {
        var n = signal.Length;
        var nextPowerOfTwo = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));
        var padded = new double[nextPowerOfTwo];
        Array.Copy(signal, padded, n);

        var complexSignal = padded.Select(v => new Complex(v, 0)).ToArray();
        Fourier.Forward(complexSignal, FourierOptions.NoScaling);

        for (int i = 1; i < nextPowerOfTwo / 2; i++)
        {
            complexSignal[i] *= 2.0;
        }

        for (int i = nextPowerOfTwo / 2 + 1; i < nextPowerOfTwo; i++)
        {
            complexSignal[i] = Complex.Zero;
        }

        Fourier.Inverse(complexSignal, FourierOptions.NoScaling);

        var result = new Complex[n];
        Array.Copy(complexSignal, result, n);

        return result;
    }

    private static CavitationIntensityLevel DetermineIntensityLevel(double intensity, CavitationSettings settings)
    {
        if (intensity >= settings.IntensityThresholdCritical)
            return CavitationIntensityLevel.Critical;
        if (intensity >= settings.IntensityThresholdSevere)
            return CavitationIntensityLevel.Severe;
        if (intensity >= settings.IntensityThresholdModerate)
            return CavitationIntensityLevel.Moderate;
        if (intensity >= settings.IntensityThresholdMild)
            return CavitationIntensityLevel.Mild;
        return CavitationIntensityLevel.None;
    }

    private static string GenerateRecommendation(CavitationIntensityLevel level, double intensity)
    {
        return level switch
        {
            CavitationIntensityLevel.Critical => "紧急：立即减负荷至30%以下，检查尾水管压力，考虑停机检查",
            CavitationIntensityLevel.Severe => "严重：建议减负荷至50%以下，增加补气量，监测空化发展趋势",
            CavitationIntensityLevel.Moderate => "注意：建议减负荷15-20%，检查补气系统运行状态",
            CavitationIntensityLevel.Mild => "轻微：建议优化运行工况，增加监测频次",
            _ => "正常：空化指标在允许范围内，继续正常监测"
        };
    }

    private static double CalculateSuggestedLoadReduction(CavitationIntensityLevel level)
    {
        return level switch
        {
            CavitationIntensityLevel.Critical => 70.0,
            CavitationIntensityLevel.Severe => 50.0,
            CavitationIntensityLevel.Moderate => 20.0,
            CavitationIntensityLevel.Mild => 5.0,
            _ => 0.0
        };
    }

    private static bool IsPressurePoint(int pointId)
    {
        return IsSpiralCasePressurePoint(pointId) || IsDraftTubePressurePoint(pointId);
    }

    private static bool IsSpiralCasePressurePoint(int pointId)
    {
        return pointId is >= 1 and <= 5;
    }

    private static bool IsDraftTubePressurePoint(int pointId)
    {
        return pointId is >= 6 and <= 10;
    }

    private async Task SaveResult(CavitationMonitoringResult result)
    {
        try
        {
            using var connection = _dbContext.CreateConnection();
            await connection.ExecuteAsync(@"
                INSERT INTO cavitation_monitoring_results (
                    unit_id, analysis_time, high_frequency_energy, modulation_index,
                    cavitation_characteristic_freq, cavitation_intensity, intensity_level,
                    demodulated_amplitude, base_pressure_rms, high_freq_rms,
                    exceeds_threshold, recommended_action, suggested_load_reduction
                ) VALUES (
                    @UnitId, @AnalysisTime, @HighFrequencyEnergy, @ModulationIndex,
                    @CavitationCharacteristicFreq, @CavitationIntensity, @IntensityLevel,
                    @DemodulatedAmplitude, @BasePressureRms, @HighFreqRms,
                    @ExceedsThreshold, @RecommendedAction, @SuggestedLoadReduction
                )", result);

            Telemetry.CavitationAnalyses.Add(1,
                new KeyValuePair<string, object?>("level", result.IntensityLevel.ToString()));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save cavitation monitoring result for unit {UnitId}", result.UnitId);
        }
    }

    public CavitationMonitoringResult? GetLastResult(int unitId)
    {
        lock (_lock)
        {
            return _lastResults.TryGetValue(unitId, out var result) ? result : null;
        }
    }

    public BubbleCloudAnimationState GetBubbleCloudState(int unitId)
    {
        var result = GetLastResult(unitId);
        var intensity = result?.CavitationIntensity ?? 0;
        var isActive = result?.ExceedsThreshold ?? false;

        var state = new BubbleCloudAnimationState
        {
            UnitId = unitId,
            IsActive = isActive,
            Intensity = intensity,
            Bubbles = GenerateBubbleParticles(isActive, intensity)
        };

        return state;
    }

    private static List<BubbleParticle> GenerateBubbleParticles(bool isActive, double intensity)
    {
        if (!isActive) return new List<BubbleParticle>();

        var random = new Random();
        var count = (int)(intensity * 50) + 10;
        var bubbles = new List<BubbleParticle>();

        for (int i = 0; i < count; i++)
        {
            bubbles.Add(new BubbleParticle
            {
                X = random.NextDouble() * 100,
                Y = 80 + random.NextDouble() * 20,
                Radius = 2 + random.NextDouble() * 6 * intensity,
                Opacity = 0.3 + random.NextDouble() * 0.5,
                RiseSpeed = 0.5 + random.NextDouble() * 1.5 * intensity,
                HorizontalDrift = (random.NextDouble() - 0.5) * 0.5
            });
        }

        return bubbles;
    }

    public async Task<List<CavitationMonitoringResult>> GetHistory(int unitId, int limit = 100)
    {
        using var connection = _dbContext.CreateConnection();
        var results = await connection.QueryAsync<CavitationMonitoringResult>(@"
            SELECT * FROM cavitation_monitoring_results
            WHERE unit_id = @UnitId
            ORDER BY analysis_time DESC
            LIMIT @Limit",
            new { UnitId = unitId, Limit = limit });
        return results.ToList();
    }

    private static bool IsOperatingPoint(int pointId)
    {
        return pointId >= 20 && pointId <= 43;
    }

    private OperatingZone DetermineOperatingZone(int unitId, CavitationSettings settings)
    {
        List<MeasurementData>? opData;
        lock (_lock)
        {
            _operatingBuffers.TryGetValue(unitId, out opData);
        }

        if (opData == null || opData.Count == 0)
        {
            return OperatingZone.MidLoad;
        }

        var latestData = opData
            .Where(d => d.Timestamp >= DateTime.UtcNow.AddMinutes(-1))
            .ToList();

        if (latestData.Count == 0) return OperatingZone.MidLoad;

        var gvOpening = latestData
            .Where(d => d.PointId == settings.GuideVaneOpeningPointId)
            .OrderByDescending(d => d.Timestamp)
            .Select(d => d.Value)
            .FirstOrDefault();

        var power = latestData
            .Where(d => d.PointId == settings.PowerPointId)
            .OrderByDescending(d => d.Timestamp)
            .Select(d => d.Value)
            .FirstOrDefault();

        if (gvOpening < 5 && power < settings.RatedPowerMw * 0.05)
            return OperatingZone.Shutdown;

        var loadPct = (power / settings.RatedPowerMw) * 100;

        if (loadPct < settings.LowLoadThresholdPct)
            return OperatingZone.LowLoad;
        if (loadPct < settings.MidLoadThresholdPct)
            return OperatingZone.MidLoad;
        return OperatingZone.HighLoad;
    }

    private static (double Freq, double Amp) DetectVortexRope(
        SpectrumData dtSpectrum, CavitationSettings settings)
    {
        if (dtSpectrum.Frequencies.Count == 0) return (0, 0);

        double maxAmp = 0;
        double maxFreq = 0;

        for (int i = 0; i < dtSpectrum.Frequencies.Count; i++)
        {
            var freq = dtSpectrum.Frequencies[i];
            if (freq >= settings.VortexRopeFreqMinHz && freq <= settings.VortexRopeFreqMaxHz)
            {
                if (dtSpectrum.Amplitudes[i] > maxAmp)
                {
                    maxAmp = dtSpectrum.Amplitudes[i];
                    maxFreq = freq;
                }
            }
        }

        var meanAmp = dtSpectrum.Amplitudes
            .Where((a, i) => dtSpectrum.Frequencies[i] >= settings.VortexRopeFreqMinHz &&
                             dtSpectrum.Frequencies[i] <= settings.VortexRopeFreqMaxHz)
            .DefaultIfEmpty(0)
            .Average();

        var snr = meanAmp > 0 ? maxAmp / meanAmp : 0;
        if (snr < 2.0) return (0, 0);

        return (maxFreq, maxAmp);
    }

    private static (double Start, double End) CalculateAdaptiveBand(
        CavitationSettings settings, OperatingZone zone, double vortexRopeFreq)
    {
        var baseStart = settings.HighFreqBandStartHz;
        var baseEnd = settings.HighFreqBandEndHz;

        if (vortexRopeFreq > 0)
        {
            var maxHarmonic = 0;
            for (int harmonic = 1; harmonic <= 100; harmonic++)
            {
                var harmonicFreq = vortexRopeFreq * harmonic;
                if (harmonicFreq < baseEnd * 0.8)
                    maxHarmonic = harmonic;
                else
                    break;
            }

            if (maxHarmonic > 0)
            {
                var exclusionBand = vortexRopeFreq * maxHarmonic + vortexRopeFreq * 2;
                baseStart = Math.Max(baseStart, exclusionBand);
            }
        }

        if (zone == OperatingZone.LowLoad)
        {
            baseStart *= settings.LowLoadFreqBoostFactor;
            baseStart = Math.Min(baseStart, baseEnd * 0.5);
        }

        if (baseStart >= baseEnd)
        {
            baseStart = settings.HighFreqBandStartHz;
        }

        return (baseStart, baseEnd);
    }

    private static double CalculateCavitationVortexRatio(
        SpectrumData dtSpectrum, double vortexRopeFreq,
        double adaptiveStart, double adaptiveEnd, double samplingRate)
    {
        if (vortexRopeFreq <= 0 || dtSpectrum.Frequencies.Count == 0)
            return 1.0;

        var cavitationEnergy = 0.0;
        var vortexHarmonicEnergy = 0.0;

        for (int i = 0; i < dtSpectrum.Frequencies.Count; i++)
        {
            var freq = dtSpectrum.Frequencies[i];
            var amp = dtSpectrum.Amplitudes[i];

            if (freq >= adaptiveStart && freq <= adaptiveEnd)
            {
                cavitationEnergy += amp * amp;

                if (vortexRopeFreq > 0)
                {
                    var isHarmonic = false;
                    for (int harmonic = 1; harmonic <= 50; harmonic++)
                    {
                        var harmonicFreq = vortexRopeFreq * harmonic;
                        if (Math.Abs(freq - harmonicFreq) < 1.0)
                        {
                            isHarmonic = true;
                            break;
                        }
                    }
                    if (isHarmonic)
                    {
                        vortexHarmonicEnergy += amp * amp;
                    }
                }
            }
        }

        if (cavitationEnergy == 0) return 1.0;

        var ratio = (cavitationEnergy - vortexHarmonicEnergy) / cavitationEnergy;
        return Math.Max(0, Math.Min(1, ratio));
    }

    private static double ApplyVortexCorrection(
        double rawIntensity, double cavitationVortexRatio,
        OperatingZone zone, CavitationSettings settings)
    {
        var correctionFactor = cavitationVortexRatio;

        if (zone == OperatingZone.LowLoad)
        {
            correctionFactor *= 0.5;
        }
        else if (zone == OperatingZone.HighLoad)
        {
            correctionFactor *= 1.2;
        }

        if (cavitationVortexRatio < settings.CavitationVortexRatioThreshold)
        {
            correctionFactor *= 0.3;
        }

        return rawIntensity * correctionFactor;
    }

    private static VortexPattern ClassifyVortexPattern(
        double vortexAmp, double cavitationIntensity,
        double cavitationVortexRatio, CavitationSettings settings)
    {
        var hasVortex = vortexAmp > 0.01;
        var hasCavitation = cavitationIntensity > settings.IntensityThresholdMild * 0.5;

        if (hasVortex && hasCavitation)
            return VortexPattern.Mixed;
        if (hasVortex)
            return VortexPattern.VortexRope;
        if (hasCavitation)
            return VortexPattern.CavitationBubble;
        return VortexPattern.None;
    }

    private static string GenerateRecommendation(
        CavitationIntensityLevel level, double intensity,
        VortexPattern pattern, OperatingZone zone)
    {
        var baseMsg = level switch
        {
            CavitationIntensityLevel.Critical => $"【紧急】空化强度危急（{intensity:F3}），需立即减负荷70%以上，检查转轮状态。",
            CavitationIntensityLevel.Severe => $"【严重】空化强度严重（{intensity:F3}），建议减负荷50%，加强监测。",
            CavitationIntensityLevel.Moderate => $"【注意】空化强度中等（{intensity:F3}），建议减负荷20%，密切关注。",
            CavitationIntensityLevel.Mild => $"【轻微】存在轻微空化（{intensity:F3}），请持续监测。",
            _ => "空化监测正常。"
        };

        if (pattern == VortexPattern.VortexRope)
        {
            baseMsg += " 检测到尾水管涡带脉动，已自动调整检测频带排除干扰。";
        }
        else if (pattern == VortexPattern.Mixed)
        {
            baseMsg += " 检测到涡带与空化混合现象，建议适当调整负荷避开不稳定区。";
        }

        if (zone == OperatingZone.LowLoad)
        {
            baseMsg += " 当前处于低负荷区，建议尽量维持30%以上负荷运行。";
        }

        return baseMsg;
    }

    private static double CalculateSuggestedLoadReduction(
        CavitationIntensityLevel level, OperatingZone zone)
    {
        var baseReduction = level switch
        {
            CavitationIntensityLevel.Critical => 70.0,
            CavitationIntensityLevel.Severe => 50.0,
            CavitationIntensityLevel.Moderate => 20.0,
            CavitationIntensityLevel.Mild => 5.0,
            _ => 0.0
        };

        if (zone == OperatingZone.LowLoad && baseReduction > 0)
        {
            baseReduction = Math.Min(baseReduction, 20.0);
        }

        return baseReduction;
    }
}
