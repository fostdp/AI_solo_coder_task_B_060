using System.Reflection;
using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;
using System.Numerics;

namespace PumpedStorageMonitoring.Tests;

public class CavitationMonitoringTests
{
    private readonly CavitationSettings _defaultSettings;
    private readonly Mock<DatabaseContext> _mockDbContext;
    private readonly Mock<ILogger<CavitationMonitoringService>> _mockLogger;
    private readonly Mock<IOptions<CavitationSettings>> _mockOptions;

    public CavitationMonitoringTests()
    {
        _defaultSettings = new CavitationSettings();
        _mockOptions = new Mock<IOptions<CavitationSettings>>();
        _mockOptions.Setup(o => o.Value).Returns(_defaultSettings);

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(c => c.GetConnectionString("TimescaleDB")).Returns("Host=localhost;Database=test");
        _mockDbContext = new Mock<DatabaseContext>(mockConfig.Object);

        _mockLogger = new Mock<ILogger<CavitationMonitoringService>>();
    }

    private CavitationMonitoringService CreateService()
    {
        return new CavitationMonitoringService(_mockDbContext.Object, _mockOptions.Object, _mockLogger.Object);
    }

    #region 解调分析准确性测试

    [Fact]
    public void HilbertTransform_SinusoidalSignal_ReturnsAnalyticSignal()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("HilbertTransform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var n = 256;
        var freq = 10.0;
        var signal = new double[n];
        for (int i = 0; i < n; i++)
        {
            signal[i] = Math.Sin(2 * Math.PI * freq * i / n);
        }

        var result = (Complex[])method.Invoke(null, new object[] { signal })!;

        Assert.Equal(n, result.Length);

        var envelope = result.Select(c => c.Magnitude).ToArray();
        var meanEnvelope = envelope.Average();
        Assert.True(meanEnvelope > 0.8, $"包络均值应接近1.0，实际为{meanEnvelope:F4}");
    }

    [Fact]
    public void HilbertTransform_ConstantSignal_EnvelopeApproachesConstant()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("HilbertTransform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var n = 256;
        var signal = Enumerable.Repeat(5.0, n).ToArray();

        var result = (Complex[])method.Invoke(null, new object[] { signal })!;

        var envelope = result.Select(c => c.Magnitude).ToArray();
        var meanEnvelope = envelope.Skip(10).Take(n - 20).Average();

        Assert.True(Math.Abs(meanEnvelope - 5.0) < 0.5,
            $"常量信号的包络应接近5.0，实际为{meanEnvelope:F4}");
    }

    [Fact]
    public void HilbertTransform_ModulatedSignal_ExtractsEnvelope()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("HilbertTransform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var n = 1024;
        var carrierFreq = 50.0;
        var modFreq = 3.0;
        var modDepth = 0.5;
        var signal = new double[n];

        for (int i = 0; i < n; i++)
        {
            var t = (double)i / n;
            signal[i] = (1 + modDepth * Math.Sin(2 * Math.PI * modFreq * t)) *
                         Math.Sin(2 * Math.PI * carrierFreq * t);
        }

        var result = (Complex[])method.Invoke(null, new object[] { signal })!;
        var envelope = result.Select(c => c.Magnitude).ToArray();

        var centerEnvelope = envelope.Skip(n / 4).Take(n / 2).ToArray();
        var maxEnv = centerEnvelope.Max();
        var minEnv = centerEnvelope.Min();

        var measuredModDepth = (maxEnv - minEnv) / (maxEnv + minEnv);

        Assert.True(Math.Abs(measuredModDepth - modDepth) < 0.2,
            $"测量调制深度{measuredModDepth:F4}应接近理论值{modDepth:F4}");
    }

    [Fact]
    public void PerformDemodulation_WithKnownCavitationFrequency_DetectsCharacteristicFreq()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("PerformDemodulation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var n = 512;
        var carrierFreq = 150.0;
        var modFreq = 5.0;
        var data = new List<(DateTime Timestamp, double Value)>();
        var baseTime = DateTime.UtcNow.AddSeconds(-5);

        for (int i = 0; i < n; i++)
        {
            var t = (double)i / n * 5.0;
            var amplitude = (1 + 0.6 * Math.Sin(2 * Math.PI * modFreq * t)) *
                            Math.Sin(2 * Math.PI * carrierFreq * t);
            data.Add((baseTime.AddSeconds(t), amplitude));
        }

        var result = (SpectrumData)method.Invoke(null,
            new object[] { data, 150.0, 100.0, 500.0 })!;

        Assert.True(result.Frequencies.Count > 0, "解调频谱不应为空");
        Assert.True(result.DominantAmplitude > 0, "主频率幅值应大于0");

        var lowFreqPeaks = result.Frequencies
            .Zip(result.Amplitudes, (f, a) => new { Freq = f, Amp = a })
            .Where(p => p.Freq > 1.0 && p.Freq < 20.0)
            .OrderByDescending(p => p.Amp)
            .ToList();

        if (lowFreqPeaks.Count > 0)
        {
            var detectedFreq = lowFreqPeaks.First().Freq;
            Assert.True(Math.Abs(detectedFreq - modFreq) < 3.0,
                $"检测到特征频率{detectedFreq:F1}Hz应接近{modFreq:F1}Hz");
        }
    }

    [Fact]
    public void CalculateFFT_PureSineWave_DetectsCorrectFrequency()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateFFT", BindingFlags.NonPublic | BindingFlags.Static)!;

        var n = 512;
        var targetFreq = 15.0;
        var duration = 5.0;
        var data = new List<(DateTime Timestamp, double Value)>();
        var baseTime = DateTime.UtcNow.AddSeconds(-duration);

        for (int i = 0; i < n; i++)
        {
            var t = (double)i / n * duration;
            data.Add((baseTime.AddSeconds(t), Math.Sin(2 * Math.PI * targetFreq * t)));
        }

        var result = (SpectrumData)method.Invoke(null, new object[] { data })!;

        Assert.True(result.DominantFrequency > 0, "主频率应大于0");
        Assert.True(Math.Abs(result.DominantFrequency - targetFreq) < 2.0,
            $"检测频率{result.DominantFrequency:F2}Hz应接近{targetFreq}Hz");
    }

    [Fact]
    public void CalculateFFT_NoiseOnly_NoDominantPeak()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateFFT", BindingFlags.NonPublic | BindingFlags.Static)!;

        var n = 256;
        var random = new Random(42);
        var data = new List<(DateTime Timestamp, double Value)>();
        var baseTime = DateTime.UtcNow.AddSeconds(-5);

        for (int i = 0; i < n; i++)
        {
            data.Add((baseTime.AddSeconds((double)i / n * 5), (random.NextDouble() - 0.5) * 2));
        }

        var result = (SpectrumData)method.Invoke(null, new object[] { data })!;

        var maxAmp = result.Amplitudes.Max();
        var meanAmp = result.Amplitudes.Average();
        var peakToMean = maxAmp / meanAmp;

        Assert.True(peakToMean < 20,
            $"白噪声频谱峰均比{peakToMean:F2}应较小");
    }

    [Fact]
    public void CalculateBandEnergy_TargetedBand_CalculatesCorrectly()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateBandEnergy", BindingFlags.NonPublic | BindingFlags.Static)!;

        var spectrum = new SpectrumData
        {
            Frequencies = Enumerable.Range(0, 100).Select(i => (double)i * 5).ToList(),
            Amplitudes = Enumerable.Range(0, 100).Select(i =>
                i * 5 >= 100 && i * 5 <= 500 ? 0.5 : 0.01).ToList()
        };

        var energy = (double)method.Invoke(null,
            new object[] { spectrum, 100.0, 500.0, 500.0 })!;

        Assert.True(energy > 0, "带能量应大于0");
        Assert.True(energy < 1.0, $"带能量{energy:F4}应在合理范围内");
    }

    [Fact]
    public void CalculateModulationIndex_WithSidebands_ReturnsCorrectIndex()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateModulationIndex", BindingFlags.NonPublic | BindingFlags.Static)!;

        var baseFreqIndex = 5;
        var baseAmp = 1.0;
        var frequencies = new List<double>();
        var amplitudes = new List<double>();

        for (int i = 0; i < 200; i++)
        {
            frequencies.Add(i * 0.5);
            if (i == baseFreqIndex)
                amplitudes.Add(baseAmp);
            else if (Math.Abs(frequencies[i] - (150.0 + frequencies[baseFreqIndex])) < 2.0)
                amplitudes.Add(0.3);
            else
                amplitudes.Add(0.001);
        }

        var spectrum = new SpectrumData
        {
            Frequencies = frequencies,
            Amplitudes = amplitudes,
            DominantFrequency = frequencies[baseFreqIndex],
            DominantAmplitude = baseAmp
        };

        var modIndex = (double)method.Invoke(null,
            new object[] { spectrum, baseFreqIndex, 150.0 })!;

        Assert.True(modIndex > 0, "调制指数应大于0");
        Assert.True(Math.Abs(modIndex - 0.3) < 0.1,
            $"调制指数{modIndex:F4}应接近0.3");
    }

    #endregion

    #region 空化强度等级划分测试

    [Fact]
    public void DetermineIntensityLevel_BelowAllThresholds_ReturnsNone()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("DetermineIntensityLevel", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new CavitationSettings();
        var result = (CavitationIntensityLevel)method.Invoke(null,
            new object[] { 0.005, settings })!;

        Assert.Equal(CavitationIntensityLevel.None, result);
    }

    [Theory]
    [InlineData(0.025, CavitationIntensityLevel.Mild)]
    [InlineData(0.06, CavitationIntensityLevel.Moderate)]
    [InlineData(0.12, CavitationIntensityLevel.Severe)]
    [InlineData(0.20, CavitationIntensityLevel.Critical)]
    public void DetermineIntensityLevel_AtVariousLevels_ReturnsCorrectLevel(
        double intensity, CavitationIntensityLevel expected)
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("DetermineIntensityLevel", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new CavitationSettings();
        var result = (CavitationIntensityLevel)method.Invoke(null,
            new object[] { intensity, settings })!;

        Assert.Equal(expected, result);
    }

    [Fact]
    public void DetermineIntensityLevel_ExactlyAtMildThreshold_ReturnsMild()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("DetermineIntensityLevel", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new CavitationSettings();
        var result = (CavitationIntensityLevel)method.Invoke(null,
            new object[] { settings.IntensityThresholdMild, settings })!;

        Assert.Equal(CavitationIntensityLevel.Mild, result);
    }

    [Fact]
    public void DetermineIntensityLevel_JustBelowMild_ReturnsNone()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("DetermineIntensityLevel", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new CavitationSettings();
        var result = (CavitationIntensityLevel)method.Invoke(null,
            new object[] { settings.IntensityThresholdMild - 0.001, settings })!;

        Assert.Equal(CavitationIntensityLevel.None, result);
    }

    [Fact]
    public void DetermineIntensityLevel_CustomSettings_RespectsCustomThresholds()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("DetermineIntensityLevel", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new CavitationSettings
        {
            IntensityThresholdMild = 0.01,
            IntensityThresholdModerate = 0.03,
            IntensityThresholdSevere = 0.08,
            IntensityThresholdCritical = 0.12
        };

        var result = (CavitationIntensityLevel)method.Invoke(null,
            new object[] { 0.02, settings })!;

        Assert.Equal(CavitationIntensityLevel.Moderate, result);
    }

    #endregion

    #region 气泡云动画与空化强度相关性测试

    [Fact]
    public void GenerateBubbleParticles_Inactive_NoBubbles()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateBubbleParticles", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (List<BubbleParticle>)method.Invoke(null,
            new object[] { false, 0.0 })!;

        Assert.Empty(result);
    }

    [Fact]
    public void GenerateBubbleParticles_Active_ProducesBubbles()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateBubbleParticles", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (List<BubbleParticle>)method.Invoke(null,
            new object[] { true, 0.1 })!;

        Assert.NotEmpty(result);
    }

    [Fact]
    public void GenerateBubbleParticles_HigherIntensity_MoreBubbles()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateBubbleParticles", BindingFlags.NonPublic | BindingFlags.Static)!;

        var lowBubbles = (List<BubbleParticle>)method.Invoke(null,
            new object[] { true, 0.05 })!;
        var highBubbles = (List<BubbleParticle>)method.Invoke(null,
            new object[] { true, 0.2 })!;

        Assert.True(highBubbles.Count >= lowBubbles.Count,
            $"高强度气泡数{highBubbles.Count}应不小于低强度{lowBubbles.Count}");
    }

    [Fact]
    public void GenerateBubbleParticles_BubblesInDraftTubeRegion()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateBubbleParticles", BindingFlags.NonPublic | BindingFlags.Static)!;

        var bubbles = (List<BubbleParticle>)method.Invoke(null,
            new object[] { true, 0.1 })!;

        Assert.All(bubbles, b =>
        {
            Assert.True(b.Y >= 80, $"气泡Y坐标{b.Y}应在尾水管区域(>=80)");
            Assert.True(b.Radius > 0, "气泡半径应大于0");
            Assert.True(b.Opacity > 0 && b.Opacity <= 1, "气泡透明度应在(0,1]范围");
            Assert.True(b.RiseSpeed > 0, "气泡上升速度应大于0");
        });
    }

    [Fact]
    public void GenerateBubbleParticles_HighIntensity_LargerFasterBubbles()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateBubbleParticles", BindingFlags.NonPublic | BindingFlags.Static)!;

        var lowBubbles = (List<BubbleParticle>)method.Invoke(null,
            new object[] { true, 0.05 })!;
        var highBubbles = (List<BubbleParticle>)method.Invoke(null,
            new object[] { true, 0.3 })!;

        if (lowBubbles.Count > 0 && highBubbles.Count > 0)
        {
            var avgRadiusLow = lowBubbles.Average(b => b.Radius);
            var avgRadiusHigh = highBubbles.Average(b => b.Radius);
            Assert.True(avgRadiusHigh > avgRadiusLow,
                $"高时空化气泡平均半径{avgRadiusHigh:F2}应大于低时{avgRadiusLow:F2}");
        }
    }

    [Fact]
    public void GetBubbleCloudState_NoResult_ReturnsInactive()
    {
        var service = CreateService();
        var state = service.GetBubbleCloudState(999);

        Assert.False(state.IsActive);
        Assert.Empty(state.Bubbles);
    }

    #endregion

    #region 减负荷建议合理性测试

    [Fact]
    public void GenerateRecommendation_CriticalLevel_ContainsUrgentAdvice()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { CavitationIntensityLevel.Critical, 0.2 })!;

        Assert.Contains("紧急", result);
        Assert.Contains("减负荷", result);
    }

    [Fact]
    public void GenerateRecommendation_SevereLevel_ContainsStrongAdvice()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { CavitationIntensityLevel.Severe, 0.12 })!;

        Assert.Contains("严重", result);
        Assert.Contains("减负荷", result);
    }

    [Fact]
    public void GenerateRecommendation_ModerateLevel_ContainsCautiousAdvice()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { CavitationIntensityLevel.Moderate, 0.06 })!;

        Assert.Contains("注意", result);
    }

    [Fact]
    public void GenerateRecommendation_MildLevel_ContainsMonitoringAdvice()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { CavitationIntensityLevel.Mild, 0.03 })!;

        Assert.Contains("轻微", result);
    }

    [Fact]
    public void GenerateRecommendation_NoneLevel_ReportsNormal()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { CavitationIntensityLevel.None, 0.005 })!;

        Assert.Contains("正常", result);
    }

    [Theory]
    [InlineData(CavitationIntensityLevel.Critical, 70.0)]
    [InlineData(CavitationIntensityLevel.Severe, 50.0)]
    [InlineData(CavitationIntensityLevel.Moderate, 20.0)]
    [InlineData(CavitationIntensityLevel.Mild, 5.0)]
    [InlineData(CavitationIntensityLevel.None, 0.0)]
    public void CalculateSuggestedLoadReduction_MatchesExpectedLevel(
        CavitationIntensityLevel level, double expectedReduction)
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateSuggestedLoadReduction", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (double)method.Invoke(null, new object[] { level })!;

        Assert.Equal(expectedReduction, result);
    }

    [Fact]
    public void SuggestedLoadReduction_HigherLevel_GreaterReduction()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateSuggestedLoadReduction", BindingFlags.NonPublic | BindingFlags.Static)!;

        var mild = (double)method.Invoke(null,
            new object[] { CavitationIntensityLevel.Mild })!;
        var severe = (double)method.Invoke(null,
            new object[] { CavitationIntensityLevel.Severe })!;
        var critical = (double)method.Invoke(null,
            new object[] { CavitationIntensityLevel.Critical })!;

        Assert.True(mild < severe, "轻微减负荷应小于严重减负荷");
        Assert.True(severe < critical, "严重减负荷应小于危急减负荷");
    }

    #endregion

    #region 边界与异常测试

    [Fact]
    public void HilbertTransform_SingleElement_NoThrow()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("HilbertTransform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var signal = new double[] { 1.0 };
        var result = (Complex[])method.Invoke(null, new object[] { signal })!;

        Assert.Single(result);
    }

    [Fact]
    public void HilbertTransform_TwoElements_NoThrow()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("HilbertTransform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var signal = new double[] { 1.0, -1.0 };
        var result = (Complex[])method.Invoke(null, new object[] { signal })!;

        Assert.Equal(2, result.Length);
    }

    [Fact]
    public void CalculateFFT_SingleDataPoint_ReturnsEmptySpectrum()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateFFT", BindingFlags.NonPublic | BindingFlags.Static)!;

        var data = new List<(DateTime Timestamp, double Value)>
        {
            (DateTime.UtcNow, 1.0)
        };

        var result = (SpectrumData)method.Invoke(null, new object[] { data })!;

        Assert.Empty(result.Frequencies);
        Assert.Empty(result.Amplitudes);
    }

    [Fact]
    public void CalculateBandEnergy_EmptyBand_ReturnsZero()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateBandEnergy", BindingFlags.NonPublic | BindingFlags.Static)!;

        var spectrum = new SpectrumData
        {
            Frequencies = new List<double> { 10, 20, 30 },
            Amplitudes = new List<double> { 0.1, 0.2, 0.3 }
        };

        var energy = (double)method.Invoke(null,
            new object[] { spectrum, 1000.0, 2000.0, 500.0 })!;

        Assert.Equal(0.0, energy);
    }

    [Fact]
    public void CalculateModulationIndex_ZeroBaseAmplitude_ReturnsZero()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateModulationIndex", BindingFlags.NonPublic | BindingFlags.Static)!;

        var spectrum = new SpectrumData
        {
            Frequencies = new List<double> { 5, 10, 155 },
            Amplitudes = new List<double> { 0.00001, 0.001, 0.3 }
        };

        var result = (double)method.Invoke(null,
            new object[] { spectrum, 0, 150.0 })!;

        Assert.Equal(0.0, result);
    }

    [Fact]
    public void CalculateModulationIndex_InvalidBaseIndex_ReturnsZero()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("CalculateModulationIndex", BindingFlags.NonPublic | BindingFlags.Static)!;

        var spectrum = new SpectrumData
        {
            Frequencies = new List<double> { 5 },
            Amplitudes = new List<double> { 1.0 }
        };

        var result = (double)method.Invoke(null,
            new object[] { spectrum, -1, 150.0 })!;

        Assert.Equal(0.0, result);
    }

    [Fact]
    public void FindDominantFrequencyIndex_NoFrequencyInRange_ReturnsNegativeOne()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("FindDominantFrequencyIndex", BindingFlags.NonPublic | BindingFlags.Static)!;

        var spectrum = new SpectrumData
        {
            Frequencies = new List<double> { 50, 60, 70 },
            Amplitudes = new List<double> { 1.0, 0.8, 0.3 }
        };

        var result = (int)method.Invoke(null,
            new object[] { spectrum, 1.0, 20.0, 500.0 })!;

        Assert.Equal(-1, result);
    }

    [Fact]
    public async Task AnalyzeCavitation_InsufficientData_ReturnsNoneLevel()
    {
        var service = CreateService();
        var result = await service.AnalyzeCavitation(999);

        Assert.Equal(CavitationIntensityLevel.None, result.IntensityLevel);
        Assert.False(result.ExceedsThreshold);
    }

    [Fact]
    public void IsSpiralCasePressurePoint_PointId1To5_ReturnsTrue()
    {
        for (int id = 1; id <= 5; id++)
        {
            var method = typeof(CavitationMonitoringService)
                .GetMethod("IsSpiralCasePressurePoint", BindingFlags.NonPublic | BindingFlags.Static)!;
            var result = (bool)method.Invoke(null, new object[] { id })!;
            Assert.True(result, $"PointId {id} 应为蜗壳压力测点");
        }
    }

    [Fact]
    public void IsDraftTubePressurePoint_PointId6To10_ReturnsTrue()
    {
        for (int id = 6; id <= 10; id++)
        {
            var method = typeof(CavitationMonitoringService)
                .GetMethod("IsDraftTubePressurePoint", BindingFlags.NonPublic | BindingFlags.Static)!;
            var result = (bool)method.Invoke(null, new object[] { id })!;
            Assert.True(result, $"PointId {id} 应为尾水管压力测点");
        }
    }

    [Fact]
    public void IsPressurePoint_PointId11_ReturnsFalse()
    {
        var method = typeof(CavitationMonitoringService)
            .GetMethod("IsPressurePoint", BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = (bool)method.Invoke(null, new object[] { 11 })!;
        Assert.False(result);
    }

    [Fact]
    public async Task AnalyzeCavitation_WithPressureData_ProducesValidResult()
    {
        var service = CreateService();
        var unitId = 1;
        var data = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-5);

        for (int i = 0; i < 50; i++)
        {
            var t = (double)i / 50 * 5.0;
            data.Add(new MeasurementData
            {
                PointId = 3, UnitId = unitId,
                Timestamp = baseTime.AddSeconds(t),
                Value = 5.0 + 0.5 * Math.Sin(2 * Math.PI * 8 * t),
                Status = PointStatus.Normal
            });
            data.Add(new MeasurementData
            {
                PointId = 8, UnitId = unitId,
                Timestamp = baseTime.AddSeconds(t),
                Value = 3.0 + 0.3 * Math.Sin(2 * Math.PI * 12 * t),
                Status = PointStatus.Normal
            });
        }

        service.AddPressureData(unitId, data);
        var result = await service.AnalyzeCavitation(unitId);

        Assert.Equal(unitId, result.UnitId);
        Assert.True(result.AnalysisTime <= DateTime.UtcNow);
    }

    #endregion
}
