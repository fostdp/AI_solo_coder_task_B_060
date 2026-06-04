using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;
using MathNet.Numerics.Statistics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Numerics;
using PumpedStorageMonitoring.Core.Models;
using CavitationMonitor.Models;

namespace CavitationMonitor;

public interface ICavitationAnalyzer
{
    void AddData(int unitId, IEnumerable<MeasurementData> data);
    CavitationMonitoringResult Analyze(int unitId);
    CavitationMonitoringResult? GetLastResult(int unitId);
}

public class CavitationAnalyzer : ICavitationAnalyzer
{
    private readonly IOptions<CavitationSettings> _settings;
    private readonly ILogger<CavitationAnalyzer> _logger;
    private readonly Dictionary<int, List<MeasurementData>> _pressureBuffers = new();
    private readonly Dictionary<int, List<MeasurementData>> _operatingBuffers = new();
    private readonly Dictionary<int, CavitationMonitoringResult> _lastResults = new();
    private readonly object _lock = new();

    public CavitationAnalyzer(
        IOptions<CavitationSettings> settings,
        ILogger<CavitationAnalyzer> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public void AddData(int unitId, IEnumerable<MeasurementData> data)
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
                    _pressureBuffers[unitId] = new List<MeasurementData>();

                _pressureBuffers[unitId].AddRange(pressureData);

                var maxAge = TimeSpan.FromSeconds(_settings.Value.AnalysisWindowSeconds * 2);
                var cutoffTime = DateTime.UtcNow - maxAge;
                _pressureBuffers[unitId] = _pressureBuffers[unitId]
                    .Where(d => d.Timestamp >= cutoffTime).ToList();
            }

            if (operatingData.Count > 0)
            {
                if (!_operatingBuffers.ContainsKey(unitId))
                    _operatingBuffers[unitId] = new List<MeasurementData>();

                _operatingBuffers[unitId].AddRange(operatingData);

                var maxAge = TimeSpan.FromMinutes(5);
                var cutoffTime = DateTime.UtcNow - maxAge;
                _operatingBuffers[unitId] = _operatingBuffers[unitId]
                    .Where(d => d.Timestamp >= cutoffTime).ToList();
            }
        }
    }

    public CavitationMonitoringResult Analyze(int unitId)
    {
        var settings = _settings.Value;
        List<MeasurementData> bufferData;
        List<MeasurementData> operatingData;

        lock (_lock)
        {
            bufferData = _pressureBuffers.TryGetValue(unitId, out var b)
                ? new List<MeasurementData>(b) : new();
            operatingData = _operatingBuffers.TryGetValue(unitId, out var o)
                ? new List<MeasurementData>(o) : new();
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
        var recentData = bufferData.Where(d => d.Timestamp >= windowStart).ToList();

        if (recentData.Count < 50)
        {
            return new CavitationMonitoringResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                IntensityLevel = CavitationIntensityLevel.None,
                ExceedsThreshold = false
            };
        }

        var operatingZone = DetermineOperatingZone(operatingData, settings);
        var draftTubeData = recentData.Where(d => d.PointId is 1 or 2).OrderBy(d => d.Timestamp).ToList();
        var spiralCaseData = recentData.Where(d => d.PointId is 3 or 4).OrderBy(d => d.Timestamp).ToList();

        var n = Math.Min(draftTubeData.Count, spiralCaseData.Count);
        if (n < 64)
        {
            return new CavitationMonitoringResult
            {
                UnitId = unitId,
                AnalysisTime = DateTime.UtcNow,
                IntensityLevel = CavitationIntensityLevel.None,
                ExceedsThreshold = false
            };
        }

        var fftSize = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));
        var draftTubeValues = draftTubeData.Take(n).Select(d => d.Value).ToArray();
        var spiralCaseValues = spiralCaseData.Take(n).Select(d => d.Value).ToArray();

        var samplingRate = n / settings.AnalysisWindowSeconds;

        var (vortexRopeFreq, vortexRopeAmp) = DetectVortexRope(
            draftTubeValues, samplingRate, settings);

        var (adaptiveStart, adaptiveEnd) = CalculateAdaptiveBand(
            settings, operatingZone, vortexRopeFreq);

        var spectrum = ComputeFftSpectrum(draftTubeValues, fftSize, samplingRate);

        var highFreqEnergy = CalculateBandEnergy(spectrum, adaptiveStart, adaptiveEnd);
        var vortexEnergy = vortexRopeFreq > 0
            ? CalculateBandEnergy(spectrum, vortexRopeFreq - 0.5, vortexRopeFreq + 0.5)
            : 0;

        var cavitationVortexRatio = vortexEnergy > 0 ? highFreqEnergy / vortexEnergy : double.MaxValue;

        var (modulationIndex, demodulatedSpectrum) = PerformDemodulationAnalysis(
            draftTubeValues, spiralCaseValues, fftSize, samplingRate, settings);

        var cavitationIntensity = CalculateCavitationIntensity(
            highFreqEnergy, modulationIndex, cavitationVortexRatio, settings);

        cavitationIntensity = ApplyVortexCorrection(
            cavitationIntensity, operatingZone, vortexRopeFreq, cavitationVortexRatio, settings);

        var detectedPattern = ClassifyVortexPattern(
            cavitationIntensity, vortexRopeFreq, cavitationVortexRatio, settings);

        var intensityLevel = ClassifyIntensityLevel(cavitationIntensity, settings);

        var result = new CavitationMonitoringResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            HighFrequencyEnergy = highFreqEnergy,
            ModulationIndex = modulationIndex,
            CavitationCharacteristicFreq = FindDominantFrequency(spectrum, settings.HighFreqBandStartHz, settings.HighFreqBandEndHz),
            CavitationIntensity = cavitationIntensity,
            IntensityLevel = intensityLevel,
            VortexRopeFreq = vortexRopeFreq,
            VortexRopeAmplitude = vortexRopeAmp,
            OperatingZone = operatingZone,
            DetectedPattern = detectedPattern,
            AdaptiveBandStartHz = adaptiveStart,
            AdaptiveBandEndHz = adaptiveEnd,
            CavitationToVortexRatio = cavitationVortexRatio,
            BasePressureRms = Statistics.RootMeanSquare(draftTubeValues),
            HighFreqRms = Math.Sqrt(highFreqEnergy),
            ExceedsThreshold = cavitationIntensity >= settings.IntensityThresholdModerate,
            RecommendedAction = GenerateRecommendation(intensityLevel, operatingZone, detectedPattern),
            SuggestedLoadReduction = CalculateSuggestedLoadReduction(cavitationIntensity, intensityLevel, settings),
            DemodulatedSpectrumFreqs = demodulatedSpectrum.Frequencies.ToList(),
            DemodulatedSpectrumAmps = demodulatedSpectrum.Amplitudes.ToList()
        };

        lock (_lock)
        {
            _lastResults[unitId] = result;
        }

        return result;
    }

    public CavitationMonitoringResult? GetLastResult(int unitId)
    {
        lock (_lock)
        {
            return _lastResults.TryGetValue(unitId, out var result) ? result : null;
        }
    }

    private static bool IsPressurePoint(int pointId) => pointId is >= 1 and <= 4;

    private static bool IsOperatingPoint(int pointId) => pointId is 20 or 42;

    private static OperatingZone DetermineOperatingZone(
        List<MeasurementData> operatingData, CavitationSettings settings)
    {
        var powerData = operatingData.Where(d => d.PointId == settings.PowerPointId).ToList();
        var gvData = operatingData.Where(d => d.PointId == settings.GuideVaneOpeningPointId).ToList();

        if (powerData.Count == 0 && gvData.Count == 0)
            return OperatingZone.MidLoad;

        var avgPower = powerData.Count > 0 ? powerData.Average(d => d.Value) : settings.RatedPowerMw * 0.5;
        var avgGv = gvData.Count > 0 ? gvData.Average(d => d.Value) : 50.0;

        var loadPct = avgPower / settings.RatedPowerMw * 100;

        if (avgGv < 2.0 || loadPct < 5.0)
            return OperatingZone.Shutdown;
        if (loadPct < settings.LowLoadThresholdPct)
            return OperatingZone.LowLoad;
        if (loadPct < settings.MidLoadThresholdPct)
            return OperatingZone.MidLoad;
        return OperatingZone.HighLoad;
    }

    private static (double Freq, double Amp) DetectVortexRope(
        double[] signal, double samplingRate, CavitationSettings settings)
    {
        var n = signal.Length;
        var fftSize = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));
        var spectrum = ComputeFftSpectrum(signal, fftSize, samplingRate);

        var startIdx = (int)(settings.VortexRopeFreqMinHz * fftSize / samplingRate);
        var endIdx = (int)(settings.VortexRopeFreqMaxHz * fftSize / samplingRate);

        startIdx = Math.Max(1, startIdx);
        endIdx = Math.Min(spectrum.Amplitudes.Length - 1, endIdx);

        if (startIdx >= endIdx)
            return (0, 0);

        var maxAmp = 0.0;
        var maxIdx = startIdx;

        for (int i = startIdx; i <= endIdx; i++)
        {
            if (spectrum.Amplitudes[i] > maxAmp)
            {
                maxAmp = spectrum.Amplitudes[i];
                maxIdx = i;
            }
        }

        var freq = maxIdx * samplingRate / fftSize;
        return maxAmp > 5.0 ? (freq, maxAmp) : (0, 0);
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
                if (vortexRopeFreq * harmonic < baseEnd)
                    maxHarmonic = harmonic;
                else
                    break;
            }
            if (maxHarmonic > 0)
            {
                baseStart = Math.Max(baseStart, vortexRopeFreq * (maxHarmonic + 0.5));
            }
        }

        if (zone == OperatingZone.LowLoad)
        {
            baseStart *= settings.LowLoadFreqBoostFactor;
            baseStart = Math.Min(baseStart, baseEnd * 0.5);
        }

        return (baseStart, baseEnd);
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

    private static double CalculateBandEnergy(SpectrumData spectrum, double startHz, double endHz)
    {
        var energy = 0.0;
        for (int i = 0; i < spectrum.Frequencies.Length; i++)
        {
            if (spectrum.Frequencies[i] >= startHz && spectrum.Frequencies[i] <= endHz)
            {
                energy += spectrum.Amplitudes[i] * spectrum.Amplitudes[i];
            }
        }
        return energy;
    }

    private static double FindDominantFrequency(SpectrumData spectrum, double startHz, double endHz)
    {
        var maxAmp = 0.0;
        var dominantFreq = 0.0;

        for (int i = 0; i < spectrum.Frequencies.Length; i++)
        {
            if (spectrum.Frequencies[i] >= startHz && spectrum.Frequencies[i] <= endHz)
            {
                if (spectrum.Amplitudes[i] > maxAmp)
                {
                    maxAmp = spectrum.Amplitudes[i];
                    dominantFreq = spectrum.Frequencies[i];
                }
            }
        }

        return dominantFreq;
    }

    private static (double ModulationIndex, SpectrumData Spectrum) PerformDemodulationAnalysis(
        double[] draftTube, double[] spiralCase, int fftSize, double samplingRate, CavitationSettings settings)
    {
        var n = Math.Min(draftTube.Length, spiralCase.Length);
        var envelope = new double[n];

        for (int i = 0; i < n; i++)
        {
            envelope[i] = Math.Abs(draftTube[i]);
        }

        var decimated = new double[n / settings.DemodulationDecimation];
        for (int i = 0; i < decimated.Length; i++)
        {
            var sum = 0.0;
            for (int j = 0; j < settings.DemodulationDecimation; j++)
            {
                sum += envelope[i * settings.DemodulationDecimation + j];
            }
            decimated[i] = sum / settings.DemodulationDecimation;
        }

        var decimatedFftSize = (int)Math.Pow(2, Math.Ceiling(Math.Log(decimated.Length, 2)));
        var demodSpectrum = ComputeFftSpectrum(decimated, decimatedFftSize, samplingRate / settings.DemodulationDecimation);

        var modulationIndex = demodSpectrum.Amplitudes.Skip(1).Take(50).Average();
        var baseLine = demodSpectrum.Amplitudes.Average();

        return (baseLine > 0 ? modulationIndex / baseLine : 0, demodSpectrum);
    }

    private static double CalculateCavitationIntensity(
        double highFreqEnergy, double modulationIndex, double cavitationVortexRatio, CavitationSettings settings)
    {
        var normalizedEnergy = Math.Log10(highFreqEnergy + 1) / 10;
        var normalizedModulation = Math.Min(modulationIndex, 1.0);

        return (normalizedEnergy * 0.6 + normalizedModulation * 0.4) *
               Math.Min(1.0, cavitationVortexRatio / settings.CavitationVortexRatioThreshold);
    }

    private static double ApplyVortexCorrection(
        double intensity, OperatingZone zone, double vortexRopeFreq, double cavitationVortexRatio, CavitationSettings settings)
    {
        if (vortexRopeFreq <= 0)
            return intensity;

        if (cavitationVortexRatio < settings.CavitationVortexRatioThreshold)
        {
            var correction = cavitationVortexRatio / settings.CavitationVortexRatioThreshold;
            intensity *= correction * correction;
        }

        return intensity;
    }

    private static VortexPattern ClassifyVortexPattern(
        double cavitationIntensity, double vortexRopeFreq, double cavitationVortexRatio, CavitationSettings settings)
    {
        var hasVortex = vortexRopeFreq > 0;
        var hasCavitation = cavitationIntensity >= settings.IntensityThresholdMild;

        if (!hasVortex && !hasCavitation)
            return VortexPattern.None;
        if (hasVortex && !hasCavitation)
            return VortexPattern.VortexRope;
        if (!hasVortex && hasCavitation)
            return VortexPattern.CavitationBubble;
        return VortexPattern.Mixed;
    }

    private static CavitationIntensityLevel ClassifyIntensityLevel(
        double intensity, CavitationSettings settings)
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

    private static string GenerateRecommendation(
        CavitationIntensityLevel level, OperatingZone zone, VortexPattern pattern)
    {
        if (pattern == VortexPattern.VortexRope)
            return "检测到尾水管涡带，建议优化工况运行区域";

        return level switch
        {
            CavitationIntensityLevel.None => "空化状态正常",
            CavitationIntensityLevel.Mild => "轻度空化，建议持续监测",
            CavitationIntensityLevel.Moderate => "中度空化，建议适当降低负荷",
            CavitationIntensityLevel.Severe => "严重空化，请立即降低负荷",
            CavitationIntensityLevel.Critical => "危急空化，建议紧急停机检查",
            _ => "状态未知"
        };
    }

    private static double CalculateSuggestedLoadReduction(
        double intensity, CavitationIntensityLevel level, CavitationSettings settings)
    {
        return level switch
        {
            CavitationIntensityLevel.Moderate => 10.0,
            CavitationIntensityLevel.Severe => 25.0,
            CavitationIntensityLevel.Critical => 50.0,
            _ => 0
        };
    }
}
