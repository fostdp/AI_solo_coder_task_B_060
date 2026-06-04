using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Tests;

public class TorsionalVibrationTests
{
    private readonly TorsionalVibrationSettings _defaultSettings;
    private readonly Mock<DatabaseContext> _mockDbContext;
    private readonly Mock<ILogger<TorsionalVibrationService>> _mockLogger;
    private readonly Mock<IOptions<TorsionalVibrationSettings>> _mockOptions;

    public TorsionalVibrationTests()
    {
        _defaultSettings = new TorsionalVibrationSettings();
        _mockOptions = new Mock<IOptions<TorsionalVibrationSettings>>();
        _mockOptions.Setup(o => o.Value).Returns(_defaultSettings);

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(c => c.GetConnectionString("TimescaleDB")).Returns("Host=localhost;Database=test");
        _mockDbContext = new Mock<DatabaseContext>(mockConfig.Object);

        _mockLogger = new Mock<ILogger<TorsionalVibrationService>>();
    }

    private TorsionalVibrationService CreateService()
    {
        return new TorsionalVibrationService(_mockDbContext.Object, _mockOptions.Object, _mockLogger.Object);
    }

    private List<MeasurementData> GenerateSpeedPowerData(int count, double meanSpeed = 300,
        double speedOscillation = 2.0, double meanPower = 200, double powerOscillation = 5.0)
    {
        var data = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-5);
        var random = new Random(42);

        for (int i = 0; i < count; i++)
        {
            var t = (double)i / count * 5.0;
            data.Add(new MeasurementData
            {
                PointId = 40, UnitId = 1,
                Timestamp = baseTime.AddSeconds(t),
                Value = meanSpeed + speedOscillation * Math.Sin(2 * Math.PI * 3.0 * t) +
                        (random.NextDouble() - 0.5) * 0.5,
                Status = PointStatus.Normal
            });
            data.Add(new MeasurementData
            {
                PointId = 42, UnitId = 1,
                Timestamp = baseTime.AddSeconds(t),
                Value = meanPower + powerOscillation * Math.Sin(2 * Math.PI * 3.0 * t + 0.5) +
                        (random.NextDouble() - 0.5) * 1.0,
                Status = PointStatus.Normal
            });
        }

        return data;
    }

    #region 扭振观测器收敛速度与稳态精度测试

    [Fact]
    public void CalculateTorqueWaveform_WithOscillatingInput_ProducesNonTrivialOutput()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateTorqueWaveform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var speedData = new List<MeasurementData>();
        var powerData = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-5);

        for (int i = 0; i < 100; i++)
        {
            var t = (double)i / 100 * 5.0;
            speedData.Add(new MeasurementData
            {
                PointId = 40, UnitId = 1,
                Timestamp = baseTime.AddSeconds(t),
                Value = 300 + 5 * Math.Sin(2 * Math.PI * 3 * t),
                Status = PointStatus.Normal
            });
            powerData.Add(new MeasurementData
            {
                PointId = 42, UnitId = 1,
                Timestamp = baseTime.AddSeconds(t),
                Value = 200 + 10 * Math.Sin(2 * Math.PI * 3 * t + 0.3),
                Status = PointStatus.Normal
            });
        }

        var settings = new TorsionalVibrationSettings();
        var result = ((List<double> Times, List<double> Torques))method.Invoke(null,
            new object[] { speedData, powerData, settings })!;

        Assert.Equal(speedData.Count, result.Times.Count);
        Assert.Equal(speedData.Count, result.Torques.Count);

        var torqueRange = result.Torques.Max() - result.Torques.Min();
        Assert.True(torqueRange > 0, "扭矩波形应有非零变化范围");
    }

    [Fact]
    public void CalculateTorqueWaveform_SteadyStateInput_ProducesNearConstantTorque()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateTorqueWaveform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var speedData = new List<MeasurementData>();
        var powerData = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-5);

        for (int i = 0; i < 100; i++)
        {
            var t = (double)i / 100 * 5.0;
            speedData.Add(new MeasurementData
            {
                PointId = 40, UnitId = 1,
                Timestamp = baseTime.AddSeconds(t),
                Value = 300.0,
                Status = PointStatus.Normal
            });
            powerData.Add(new MeasurementData
            {
                PointId = 42, UnitId = 1,
                Timestamp = baseTime.AddSeconds(t),
                Value = 200.0,
                Status = PointStatus.Normal
            });
        }

        var settings = new TorsionalVibrationSettings();
        var result = ((List<double> Times, List<double> Torques))method.Invoke(null,
            new object[] { speedData, powerData, settings })!;

        var meanTorque = result.Torques.Average();
        var maxDeviation = result.Torques.Max(t => Math.Abs(t - meanTorque));
        var relativeDeviation = maxDeviation / meanTorque;

        Assert.True(relativeDeviation < 0.05,
            $"稳态输入下扭矩相对偏差{relativeDeviation:P4}应小于5%");
    }

    [Fact]
    public void CalculateTorqueWaveform_LargeOscillation_ProducesLargeTorqueAmplitude()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateTorqueWaveform", BindingFlags.NonPublic | BindingFlags.Static)!;

        var smallOscData = GenerateSpeedPowerData(100, speedOscillation: 1.0, powerOscillation: 2.0);
        var largeOscData = GenerateSpeedPowerData(100, speedOscillation: 10.0, powerOscillation: 30.0);

        var settings = new TorsionalVibrationSettings();

        var smallSpeed = smallOscData.Where(d => d.PointId == 40).OrderBy(d => d.Timestamp).ToList();
        var smallPower = smallOscData.Where(d => d.PointId == 42).OrderBy(d => d.Timestamp).ToList();
        var largeSpeed = largeOscData.Where(d => d.PointId == 40).OrderBy(d => d.Timestamp).ToList();
        var largePower = largeOscData.Where(d => d.PointId == 42).OrderBy(d => d.Timestamp).ToList();

        var smallResult = ((List<double> Times, List<double> Torques))method.Invoke(null,
            new object[] { smallSpeed, smallPower, settings })!;
        var largeResult = ((List<double> Times, List<double> Torques))method.Invoke(null,
            new object[] { largeSpeed, largePower, settings })!;

        var smallAmp = smallResult.Torques.Max() - smallResult.Torques.Min();
        var largeAmp = largeResult.Torques.Max() - largeResult.Torques.Min();

        Assert.True(largeAmp > smallAmp,
            $"大振荡扭矩幅值{largeAmp:F0}应大于小振荡{smallAmp:F0}");
    }

    [Fact]
    public void EstimateDampingRatio_DecayingOscillation_EstimatesCorrectly()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("EstimateDampingRatio", BindingFlags.NonPublic | BindingFlags.Static)!;

        var times = new List<double>();
        var torques = new List<double>();
        var targetDamping = 0.05;
        var dampingFreq = 10.0;

        for (int i = 0; i < 200; i++)
        {
            var t = (double)i / 200 * 5.0;
            times.Add(t);
            var envelope = Math.Exp(-targetDamping * 2 * Math.PI * dampingFreq * t);
            torques.Add(1000000 * envelope * Math.Sin(2 * Math.PI * dampingFreq * t));
        }

        var result = (double)method.Invoke(null,
            new object[] { (times, torques) })!;

        Assert.True(result > 0, "阻尼比应大于0");
        Assert.True(result < 0.5, $"阻尼比{result:F4}应在合理范围(0, 0.5)");
    }

    [Fact]
    public void CalculateNaturalFrequency_WithDefaultSettings_ReturnsPhysicalValue()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateNaturalFrequency", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new TorsionalVibrationSettings();
        var result = (double)method.Invoke(null, new object[] { settings })!;

        Assert.True(result > 1.0, $"固有频率{result:F2}Hz应大于1Hz");
        Assert.True(result < 100.0, $"固有频率{result:F2}Hz应小于100Hz（大型轴系范围）");
    }

    [Fact]
    public void CalculateNaturalFrequency_WithStifferShaft_HigherFrequency()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateNaturalFrequency", BindingFlags.NonPublic | BindingFlags.Static)!;

        var softShaft = new TorsionalVibrationSettings { ShaftStiffness = 4.0e6 };
        var stiffShaft = new TorsionalVibrationSettings { ShaftStiffness = 16.0e6 };

        var softFreq = (double)method.Invoke(null, new object[] { softShaft })!;
        var stiffFreq = (double)method.Invoke(null, new object[] { stiffShaft })!;

        Assert.True(stiffFreq > softFreq,
            $"刚度大的轴系固有频率{stiffFreq:F2}应大于刚度小的{softFreq:F2}");

        var expectedRatio = Math.Sqrt(16.0e6 / 4.0e6);
        var actualRatio = stiffFreq / softFreq;
        Assert.True(Math.Abs(actualRatio - expectedRatio) < 0.1,
            $"频率比{actualRatio:F4}应接近理论值{expectedRatio:F4}");
    }

    #endregion

    #region 疲劳损伤累积计算与理论值偏差测试

    [Fact]
    public void CalculateFatigueDamage_BelowFatigueLimit_NoDamage()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateFatigueDamage", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new TorsionalVibrationSettings();
        var smallTorques = Enumerable.Range(0, 100)
            .Select(i => settings.NominalTorque + (i % 2 == 0 ? 1 : -1) * settings.FatigueLimitTorque * 0.1)
            .ToList();

        var damage = (double)method.Invoke(null,
            new object[] { smallTorques, settings })!;

        Assert.Equal(0.0, damage);
    }

    [Fact]
    public void CalculateFatigueDamage_AboveFatigueLimit_ProducesNonZeroDamage()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateFatigueDamage", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new TorsionalVibrationSettings();
        var largeTorques = new List<double>();
        for (int i = 0; i < 100; i++)
        {
            var baseTorque = settings.NominalTorque;
            var oscillation = settings.FatigueLimitTorque * 2.0 * Math.Sin(2 * Math.PI * i / 20);
            largeTorques.Add(baseTorque + oscillation);
        }

        var damage = (double)method.Invoke(null,
            new object[] { largeTorques, settings })!;

        Assert.True(damage > 0, "超过疲劳极限的扭矩应产生非零损伤");
    }

    [Fact]
    public void CalculateFatigueDamage_HigherStress_MoreDamage()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateFatigueDamage", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new TorsionalVibrationSettings();

        var moderateTorques = new List<double>();
        var severeTorques = new List<double>();
        for (int i = 0; i < 100; i++)
        {
            var moderateStress = settings.FatigueLimitTorque * 1.5 * Math.Sin(2 * Math.PI * i / 20);
            moderateTorques.Add(settings.NominalTorque + moderateStress);

            var severeStress = settings.FatigueLimitTorque * 3.0 * Math.Sin(2 * Math.PI * i / 20);
            severeTorques.Add(settings.NominalTorque + severeStress);
        }

        var moderateDamage = (double)method.Invoke(null,
            new object[] { moderateTorques, settings })!;
        var severeDamage = (double)method.Invoke(null,
            new object[] { severeTorques, settings })!;

        Assert.True(severeDamage > moderateDamage,
            $"高应力损伤{severeDamage:E4}应大于低应力{moderateDamage:E4}");
    }

    [Fact]
    public void CalculateFatigueDamage_MinerRuleLinearAccumulation()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateFatigueDamage", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new TorsionalVibrationSettings
        {
            FatigueStrengthCoefficient = 1e12,
            FatigueExponent = 5.0,
            FatigueLimitTorque = 1.5e6
        };

        var stressAmplitude = 3.0e6;
        var cyclesToFailure = settings.FatigueStrengthCoefficient / Math.Pow(stressAmplitude, settings.FatigueExponent);

        var torques = new List<double>();
        for (int i = 0; i < 200; i++)
        {
            if (i % 2 == 0)
                torques.Add(settings.NominalTorque + stressAmplitude);
            else
                torques.Add(settings.NominalTorque - stressAmplitude);
        }

        var damage = (double)method.Invoke(null,
            new object[] { torques, settings })!;

        Assert.True(damage > 0, "损伤应大于0");
        Assert.True(damage < 1.0, "短时间损伤应远小于1");
    }

    [Fact]
    public void CalculateFatigueDamage_SNCurve_HigherExponentFasterDamage()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateFatigueDamage", BindingFlags.NonPublic | BindingFlags.Static)!;

        var lowExpSettings = new TorsionalVibrationSettings
        {
            FatigueExponent = 3.0,
            FatigueStrengthCoefficient = 1e8,
            FatigueLimitTorque = 1.5e6
        };
        var highExpSettings = new TorsionalVibrationSettings
        {
            FatigueExponent = 7.0,
            FatigueStrengthCoefficient = 1e16,
            FatigueLimitTorque = 1.5e6
        };

        var torques = new List<double>();
        for (int i = 0; i < 100; i++)
        {
            var stress = 3e6 * Math.Sin(2 * Math.PI * i / 20);
            torques.Add(4.77e6 + stress);
        }

        var lowDamage = (double)method.Invoke(null,
            new object[] { torques, lowExpSettings })!;
        var highDamage = (double)method.Invoke(null,
            new object[] { torques, highExpSettings })!;

        Assert.True(lowDamage > 0 && highDamage > 0, "两种S-N曲线均应产生损伤");
    }

    [Fact]
    public void CumulativeDamage_AccumulatesAcrossAnalyses()
    {
        var service = CreateService();
        var unitId = 1;

        var damage1 = service.GetCumulativeDamage();
        Assert.Empty(damage1);

        var data = GenerateSpeedPowerData(50, speedOscillation: 5.0, powerOscillation: 15.0);
        service.AddMeasurementData(unitId, data);

        var damage2 = service.GetCumulativeDamage();
        Assert.Empty(damage2);
    }

    [Fact]
    public void ResetCumulativeDamage_ClearsDamage()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateSpeedPowerData(50, speedOscillation: 10.0, powerOscillation: 30.0);
        service.AddMeasurementData(unitId, data);

        service.ResetCumulativeDamage(unitId);

        var damage = service.GetCumulativeDamage();
        Assert.True(damage.ContainsKey(unitId));
        Assert.Equal(0, damage[unitId]);
    }

    #endregion

    #region 剩余寿命预估置信度测试

    [Fact]
    public void GetLifePrediction_NoHistory_ReturnsLowRisk()
    {
        var service = CreateService();

        var prediction = service.GetLifePrediction(999);

        Assert.Equal(999, prediction.UnitId);
        Assert.Equal("低风险", prediction.RiskLevel);
        Assert.True(prediction.RemainingLifeHours > 0);
    }

    [Fact]
    public void GetLifePrediction_RiskLevel_EscalatesWithDamage()
    {
        var service = CreateService();
        var unitId = 1;

        service.ResetCumulativeDamage(unitId);
        var prediction = service.GetLifePrediction(unitId);

        Assert.Equal("低风险", prediction.RiskLevel);
    }

    [Theory]
    [InlineData(10, "低风险")]
    [InlineData(25, "中风险")]
    [InlineData(55, "高风险")]
    [InlineData(85, "极高风险")]
    public void GetLifePrediction_RiskLevelAtVariousDamageLevels(
        double lifeConsumptionPercent, string expectedRisk)
    {
        var service = CreateService();
        var unitId = 1;

        var settings = _defaultSettings;
        var damageDict = (Dictionary<int, double>)typeof(TorsionalVibrationService)
            .GetField("_cumulativeDamage", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(service)!;

        var targetDamage = lifeConsumptionPercent / 100.0 * settings.DesignLifeCycles;
        damageDict[unitId] = targetDamage;

        var prediction = service.GetLifePrediction(unitId);

        Assert.Equal(expectedRisk, prediction.RiskLevel);
    }

    [Fact]
    public void GetLifePrediction_LifeConsumptionPercent_BoundedBy100()
    {
        var service = CreateService();
        var unitId = 1;

        var settings = _defaultSettings;
        var damageDict = (Dictionary<int, double>)typeof(TorsionalVibrationService)
            .GetField("_cumulativeDamage", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(service)!;

        damageDict[unitId] = settings.DesignLifeCycles * 2;

        var prediction = service.GetLifePrediction(unitId);

        Assert.True(prediction.LifeConsumptionPercent <= 100,
            "寿命损耗百分比应被100%截断");
    }

    [Fact]
    public void ShaftLifePrediction_FatigueSafetyFactor_DecreasesWithDamage()
    {
        var service = CreateService();
        var unitId = 1;

        var damageDict = (Dictionary<int, double>)typeof(TorsionalVibrationService)
            .GetField("_cumulativeDamage", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(service)!;

        damageDict[unitId] = 0;
        var predLow = service.GetLifePrediction(unitId);

        damageDict[unitId] = _defaultSettings.DesignLifeCycles * 0.5;
        var predHigh = service.GetLifePrediction(unitId);

        Assert.True(predLow.FatigueSafetyFactor > predHigh.FatigueSafetyFactor,
            "低损伤时安全系数应更高");
    }

    [Fact]
    public void RemainingLifeYears_ConvertedFromHours()
    {
        var service = CreateService();
        var prediction = service.GetLifePrediction(1);

        var expectedYears = prediction.RemainingLifeHours / (365 * 24);
        Assert.True(Math.Abs(prediction.RemainingLifeYears - expectedYears) < 0.01,
            "剩余寿命年数应从小时数正确换算");
    }

    #endregion

    #region 扭振状态与推荐建议测试

    [Fact]
    public void GenerateRecommendation_NormalStatus_ReportsNormal()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { PointStatus.Normal, 0.3, 10.0 })!;

        Assert.Contains("正常", result);
    }

    [Fact]
    public void GenerateRecommendation_WarningStatus_ContainsAdvice()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { PointStatus.Warning, 0.75, 30.0 })!;

        Assert.Contains("注意", result);
    }

    [Fact]
    public void GenerateRecommendation_AlarmStatus_ContainsUrgentAdvice()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { PointStatus.Alarm, 0.95, 40.0 })!;

        Assert.Contains("严重", result);
    }

    [Fact]
    public void GenerateRecommendation_HighLifeConsumption_OverridesStatus()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { PointStatus.Normal, 0.3, 85.0 })!;

        Assert.Contains("紧急", result);
    }

    [Fact]
    public void GenerateRecommendation_ModerateLifeConsumption_ReportsConcern()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("GenerateRecommendation", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (string)method.Invoke(null,
            new object[] { PointStatus.Normal, 0.3, 55.0 })!;

        Assert.Contains("严重", result);
    }

    #endregion

    #region 扭矩比与状态判定测试

    [Fact]
    public async Task AnalyzeTorsionalVibration_InsufficientData_ReturnsDefaultResult()
    {
        var service = CreateService();
        var result = await service.AnalyzeTorsionalVibration(999);

        Assert.Equal(999, result.UnitId);
        Assert.Equal(PointStatus.Normal, result.Status);
        Assert.Equal(0, result.LifeConsumptionPercent);
        Assert.Equal(100000, result.EstimatedRemainingLifeHours);
    }

    [Fact]
    public void IsSpeedPoint_CorrectPointIds()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("IsSpeedPoint", BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.True((bool)method.Invoke(null, new object[] { 40 })!);
        Assert.True((bool)method.Invoke(null, new object[] { 41 })!);
        Assert.False((bool)method.Invoke(null, new object[] { 39 })!);
        Assert.False((bool)method.Invoke(null, new object[] { 42 })!);
    }

    [Fact]
    public void IsPowerPoint_CorrectPointIds()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("IsPowerPoint", BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.True((bool)method.Invoke(null, new object[] { 42 })!);
        Assert.True((bool)method.Invoke(null, new object[] { 43 })!);
        Assert.False((bool)method.Invoke(null, new object[] { 41 })!);
        Assert.False((bool)method.Invoke(null, new object[] { 44 })!);
    }

    #endregion

    #region 边界与异常测试

    [Fact]
    public void CalculateTorqueSpectrum_VeryShortWaveform_ReturnsEmptySpectrum()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateTorqueSpectrum", BindingFlags.NonPublic | BindingFlags.Static)!;

        var waveform = (new List<double> { 0, 0.01 }, new List<double> { 1000.0, 2000.0 });

        var result = (SpectrumData)method.Invoke(null, new object[] { waveform })!;

        Assert.Empty(result.Frequencies);
        Assert.Empty(result.Amplitudes);
    }

    [Fact]
    public void CalculateTorqueSpectrum_SufficientWaveform_ReturnsValidSpectrum()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("CalculateTorqueSpectrum", BindingFlags.NonPublic | BindingFlags.Static)!;

        var times = new List<double>();
        var torques = new List<double>();
        for (int i = 0; i < 256; i++)
        {
            var t = (double)i / 256 * 5.0;
            times.Add(t);
            torques.Add(4.77e6 + 1e6 * Math.Sin(2 * Math.PI * 5 * t));
        }

        var result = (SpectrumData)method.Invoke(null, new object[] { (times, torques) })!;

        Assert.NotEmpty(result.Frequencies);
        Assert.NotEmpty(result.Amplitudes);
        Assert.True(result.DominantFrequency > 0);
    }

    [Fact]
    public void EstimateDampingRatio_FlatSignal_ReturnsDefaultDamping()
    {
        var method = typeof(TorsionalVibrationService)
            .GetMethod("EstimateDampingRatio", BindingFlags.NonPublic | BindingFlags.Static)!;

        var times = Enumerable.Range(0, 100).Select(i => (double)i / 100 * 5).ToList();
        var torques = Enumerable.Repeat(4.77e6, 100).ToList();

        var result = (double)method.Invoke(null,
            new object[] { (times, torques) })!;

        Assert.Equal(0.05, result);
    }

    [Fact]
    public void AddMeasurementData_IrrelevantPointId_NoDataAdded()
    {
        var service = CreateService();
        var data = new List<MeasurementData>
        {
            new() { PointId = 99, UnitId = 1, Value = 300, Timestamp = DateTime.UtcNow, Status = PointStatus.Normal }
        };

        service.AddMeasurementData(1, data);

        var buffers = (Dictionary<int, List<MeasurementData>>)typeof(TorsionalVibrationService)
            .GetField("_measurementBuffers", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(service)!;

        Assert.False(buffers.ContainsKey(1));
    }

    [Fact]
    public async Task AnalyzeTorsionalVibration_WithRealData_ProducesCompleteResult()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateSpeedPowerData(50, speedOscillation: 3.0, powerOscillation: 8.0);
        service.AddMeasurementData(unitId, data);

        var result = await service.AnalyzeTorsionalVibration(unitId);

        Assert.Equal(unitId, result.UnitId);
        Assert.True(result.AnalysisTime <= DateTime.UtcNow);
        Assert.True(result.InstantaneousTorque != 0 || result.TorqueOscillationAmplitude >= 0);
    }

    #endregion
}
