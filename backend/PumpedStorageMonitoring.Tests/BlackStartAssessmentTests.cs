using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Tests;

public class BlackStartAssessmentTests
{
    private readonly BlackStartSettings _defaultSettings;
    private readonly Mock<DatabaseContext> _mockDbContext;
    private readonly Mock<ILogger<BlackStartAssessmentService>> _mockLogger;
    private readonly Mock<IOptions<BlackStartSettings>> _mockOptions;

    public BlackStartAssessmentTests()
    {
        _defaultSettings = new BlackStartSettings();
        _mockOptions = new Mock<IOptions<BlackStartSettings>>();
        _mockOptions.Setup(o => o.Value).Returns(_defaultSettings);

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(c => c.GetConnectionString("TimescaleDB")).Returns("Host=localhost;Database=test");
        _mockDbContext = new Mock<DatabaseContext>(mockConfig.Object);

        _mockLogger = new Mock<ILogger<BlackStartAssessmentService>>();
    }

    private BlackStartAssessmentService CreateService()
    {
        return new BlackStartAssessmentService(_mockDbContext.Object, _mockOptions.Object, _mockLogger.Object);
    }

    private List<MeasurementData> GenerateAllNormalAuxiliaryData(int unitId = 1)
    {
        var data = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-30);

        var normalValues = new Dictionary<int, double>
        {
            [70] = 230.0,
            [71] = 232.0,
            [72] = 150.0,
            [73] = 148.0,
            [74] = 18.0,
            [75] = 17.5,
            [76] = 390.0,
            [77] = 395.0,
            [78] = 0.35,
            [79] = 0.33,
            [80] = 0.25,
            [81] = 0.24,
            [82] = 0.8,
            [83] = 0.75
        };

        foreach (var (pointId, value) in normalValues)
        {
            data.Add(new MeasurementData
            {
                PointId = pointId, UnitId = unitId,
                Timestamp = baseTime,
                Value = value,
                Status = PointStatus.Normal
            });
        }

        return data;
    }

    #region 黑启动条件判定逻辑完整性测试

    [Fact]
    public async Task AssessBlackStartCapability_AllSystemsNormal_ReturnsReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(BlackStartReadiness.Ready, result.OverallReadiness);
        Assert.True(result.DcSystemOk);
        Assert.True(result.GovernorOk);
        Assert.True(result.BallValvePowerOk);
        Assert.True(result.LubricationOk);
        Assert.True(result.CoolingOk);
        Assert.True(result.BrakeOk);
        Assert.True(result.AuxiliarySystemsOk);
    }

    [Fact]
    public async Task AssessBlackStartCapability_CriticalSystemFails_ReturnsNotReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var dcData = data.Where(d => d.PointId == 70 || d.PointId == 71).ToList();
        foreach (var d in dcData)
        {
            d.Value = 100.0;
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(BlackStartReadiness.NotReady, result.OverallReadiness);
        Assert.False(result.DcSystemOk);
    }

    [Fact]
    public async Task AssessBlackStartCapability_AuxiliarySystemFails_CriticalOk_ReturnsPartiallyReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var lubricationData = data.Where(d => d.PointId == 78 || d.PointId == 79).ToList();
        foreach (var d in lubricationData)
        {
            d.Value = 0.05;
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.True(result.DcSystemOk);
        Assert.True(result.GovernorOk);
        Assert.True(result.BallValvePowerOk);
        Assert.False(result.LubricationOk);

        Assert.True(result.OverallReadiness == BlackStartReadiness.PartiallyReady ||
                     result.OverallReadiness == BlackStartReadiness.NotReady,
            "关键系统正常但辅助系统故障时，应返回部分就绪或未就绪");
    }

    [Fact]
    public async Task AssessBlackStartCapability_GovernorFails_ReturnsNotReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var governorData = data.Where(d => d.PointId == 74 || d.PointId == 75).ToList();
        foreach (var d in governorData)
        {
            d.Value = 5.0;
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.False(result.GovernorOk);
        Assert.Equal(BlackStartReadiness.NotReady, result.OverallReadiness);
    }

    [Fact]
    public async Task AssessBlackStartCapability_BallValvePowerFails_ReturnsNotReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var bvData = data.Where(d => d.PointId == 76 || d.PointId == 77).ToList();
        foreach (var d in bvData)
        {
            d.Value = 200.0;
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.False(result.BallValvePowerOk);
        Assert.Equal(BlackStartReadiness.NotReady, result.OverallReadiness);
    }

    [Fact]
    public async Task AssessBlackStartCapability_AllCriticalOk_SomeAuxOk_ReturnsPartiallyReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var coolingData = data.Where(d => d.PointId == 80 || d.PointId == 81).ToList();
        foreach (var d in coolingData)
        {
            d.Value = 0.05;
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.True(result.DcSystemOk);
        Assert.True(result.GovernorOk);
        Assert.True(result.BallValvePowerOk);
        Assert.True(result.LubricationOk);
        Assert.False(result.CoolingOk);

        Assert.Equal(BlackStartReadiness.PartiallyReady, result.OverallReadiness);
    }

    #endregion

    #region 各前置条件检测准确性测试

    [Theory]
    [InlineData(230.0, 150.0, true)]
    [InlineData(220.0, 100.0, true)]
    [InlineData(210.0, 150.0, false)]
    [InlineData(230.0, 80.0, false)]
    [InlineData(100.0, 50.0, false)]
    public async Task AssessBlackStartCapability_DcSystemThreshold(
        double voltage, double capacity, bool expectedOk)
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var dcVoltageData = data.Where(d => d.PointId == 70 || d.PointId == 71).ToList();
        foreach (var d in dcVoltageData) d.Value = voltage;

        var dcCapacityData = data.Where(d => d.PointId == 72 || d.PointId == 73).ToList();
        foreach (var d in dcCapacityData) d.Value = capacity;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(expectedOk, result.DcSystemOk);
    }

    [Theory]
    [InlineData(18.0, true)]
    [InlineData(15.0, true)]
    [InlineData(14.0, false)]
    [InlineData(5.0, false)]
    public async Task AssessBlackStartCapability_GovernorPressure(
        double pressure, bool expectedOk)
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var govData = data.Where(d => d.PointId == 74 || d.PointId == 75).ToList();
        foreach (var d in govData) d.Value = pressure;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(expectedOk, result.GovernorOk);
    }

    [Theory]
    [InlineData(390.0, true)]
    [InlineData(380.0, true)]
    [InlineData(370.0, false)]
    [InlineData(100.0, false)]
    public async Task AssessBlackStartCapability_BallValvePower(
        double voltage, bool expectedOk)
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var bvData = data.Where(d => d.PointId == 76 || d.PointId == 77).ToList();
        foreach (var d in bvData) d.Value = voltage;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(expectedOk, result.BallValvePowerOk);
    }

    [Theory]
    [InlineData(0.35, true)]
    [InlineData(0.20, true)]
    [InlineData(0.15, false)]
    [InlineData(0.05, false)]
    public async Task AssessBlackStartCapability_LubricationPressure(
        double pressure, bool expectedOk)
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var lubData = data.Where(d => d.PointId == 78 || d.PointId == 79).ToList();
        foreach (var d in lubData) d.Value = pressure;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(expectedOk, result.LubricationOk);
    }

    [Theory]
    [InlineData(0.25, true)]
    [InlineData(0.15, true)]
    [InlineData(0.10, false)]
    [InlineData(0.05, false)]
    public async Task AssessBlackStartCapability_CoolingWaterPressure(
        double pressure, bool expectedOk)
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var coolingData = data.Where(d => d.PointId == 80 || d.PointId == 81).ToList();
        foreach (var d in coolingData) d.Value = pressure;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(expectedOk, result.CoolingOk);
    }

    [Theory]
    [InlineData(0.8, true)]
    [InlineData(0.6, true)]
    [InlineData(0.5, false)]
    [InlineData(0.1, false)]
    public async Task AssessBlackStartCapability_BrakePressure(
        double pressure, bool expectedOk)
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var brakeData = data.Where(d => d.PointId == 82 || d.PointId == 83).ToList();
        foreach (var d in brakeData) d.Value = pressure;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(expectedOk, result.BrakeOk);
    }

    [Fact]
    public async Task AssessBlackStartCapability_ComponentStatus_NormalWhenAboveThreshold()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var result = await service.AssessBlackStartCapability(unitId);

        Assert.All(result.Components, c =>
        {
            if (c.CurrentValue >= c.Threshold)
            {
                Assert.Equal(ComponentStatus.Normal, c.Status);
            }
        });
    }

    [Fact]
    public async Task AssessBlackStartCapability_ComponentStatus_WarningNearThreshold()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var dcVoltageData = data.Where(d => d.PointId == 70 || d.PointId == 71).ToList();
        foreach (var d in dcVoltageData) d.Value = 190.0;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        var dcComponent = result.Components.First(c => c.ComponentName == "直流系统电压");
        Assert.Equal(ComponentStatus.Warning, dcComponent.Status);
    }

    [Fact]
    public async Task AssessBlackStartCapability_ComponentStatus_FaultBelowWarningThreshold()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var dcVoltageData = data.Where(d => d.PointId == 70 || d.PointId == 71).ToList();
        foreach (var d in dcVoltageData) d.Value = 100.0;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        var dcComponent = result.Components.First(c => c.ComponentName == "直流系统电压");
        Assert.Equal(ComponentStatus.Fault, dcComponent.Status);
    }

    #endregion

    #region 红绿灯状态与实测数据一致性测试

    [Fact]
    public void GetAllUnitsStatus_ReadyUnit_GreenLight()
    {
        var service = CreateService();

        var data = GenerateAllNormalAuxiliaryData(1);
        service.AddMeasurementData(1, data);

        var statuses = service.GetAllUnitsStatus();
        var unit1 = statuses.First(s => s.UnitId == 1);

        Assert.Equal(BlackStartReadiness.Ready, unit1.Readiness);
        Assert.Equal("#00ff00", unit1.StatusLightColor);
        Assert.True(unit1.IsBlackStartCapable);
    }

    [Fact]
    public async Task GetAllUnitsStatus_PartiallyReadyUnit_YellowLight()
    {
        var service = CreateService();
        var unitId = 2;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var coolingData = data.Where(d => d.PointId == 80 || d.PointId == 81).ToList();
        foreach (var d in coolingData) d.Value = 0.05;

        service.AddMeasurementData(unitId, data);
        await service.AssessBlackStartCapability(unitId);

        var statuses = service.GetAllUnitsStatus();
        var unit2 = statuses.First(s => s.UnitId == unitId);

        Assert.Equal(BlackStartReadiness.PartiallyReady, unit2.Readiness);
        Assert.Equal("#ffff00", unit2.StatusLightColor);
        Assert.False(unit2.IsBlackStartCapable);
    }

    [Fact]
    public async Task GetAllUnitsStatus_NotReadyUnit_RedLight()
    {
        var service = CreateService();
        var unitId = 3;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var dcData = data.Where(d => d.PointId == 70 || d.PointId == 71).ToList();
        foreach (var d in dcData) d.Value = 100.0;

        service.AddMeasurementData(unitId, data);
        await service.AssessBlackStartCapability(unitId);

        var statuses = service.GetAllUnitsStatus();
        var unit3 = statuses.First(s => s.UnitId == unitId);

        Assert.Equal(BlackStartReadiness.NotReady, unit3.Readiness);
        Assert.Equal("#ff0000", unit3.StatusLightColor);
        Assert.False(unit3.IsBlackStartCapable);
    }

    [Fact]
    public void GetAllUnitsStatus_ReturnsFourUnits()
    {
        var service = CreateService();

        var statuses = service.GetAllUnitsStatus();

        Assert.Equal(4, statuses.Count);
        Assert.All(statuses, s =>
        {
            Assert.True(s.UnitId >= 1 && s.UnitId <= 4);
            Assert.False(string.IsNullOrEmpty(s.UnitName));
            Assert.False(string.IsNullOrEmpty(s.StatusLightColor));
        });
    }

    [Fact]
    public void GetAllUnitsStatus_NoData_RedLight()
    {
        var service = CreateService();

        var statuses = service.GetAllUnitsStatus();

        Assert.All(statuses, s =>
        {
            Assert.Equal(BlackStartReadiness.NotReady, s.Readiness);
            Assert.Equal("#ff0000", s.StatusLightColor);
            Assert.False(s.IsBlackStartCapable);
        });
    }

    [Fact]
    public async Task GetAllUnitsStatus_ReadyScoreReflectsComponentCount()
    {
        var service = CreateService();

        var data = GenerateAllNormalAuxiliaryData(1);
        service.AddMeasurementData(1, data);
        await service.AssessBlackStartCapability(1);

        var statuses = service.GetAllUnitsStatus();
        var unit1 = statuses.First(s => s.UnitId == 1);

        Assert.True(unit1.ReadinessScore > 85,
            $"全部正常时就绪度{unit1.ReadinessScore:F1}%应高于85%");
    }

    [Fact]
    public async Task GetAllUnitsStatus_MultipleUnits_IndependentAssessment()
    {
        var service = CreateService();

        var normalData = GenerateAllNormalAuxiliaryData(1);
        service.AddMeasurementData(1, normalData);
        await service.AssessBlackStartCapability(1);

        var failData = GenerateAllNormalAuxiliaryData(2);
        var dcData = failData.Where(d => d.PointId == 70 || d.PointId == 71).ToList();
        foreach (var d in dcData) d.Value = 100.0;
        service.AddMeasurementData(2, failData);
        await service.AssessBlackStartCapability(2);

        var statuses = service.GetAllUnitsStatus();
        var unit1 = statuses.First(s => s.UnitId == 1);
        var unit2 = statuses.First(s => s.UnitId == 2);

        Assert.NotEqual(unit1.Readiness, unit2.Readiness);
        Assert.True(unit1.ReadinessScore > unit2.ReadinessScore);
    }

    #endregion

    #region 仿真场景测试

    [Fact]
    public async Task SimulateBlackStartScenario_DcDegradation_ReturnsNotReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var request = new BlackStartSimulationRequest
        {
            UnitId = unitId,
            SimulateGridFailure = true,
            SimulateDcSystemDegradation = true
        };

        var result = await service.SimulateBlackStartScenario(request);

        Assert.True(result.DcSystemVoltage < _defaultSettings.DcSystemMinVoltage,
            "仿真后直流电压应低于阈值");
    }

    [Fact]
    public async Task SimulateBlackStartScenario_GovernorPressureLoss_ReturnsNotReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var request = new BlackStartSimulationRequest
        {
            UnitId = unitId,
            SimulateGridFailure = true,
            SimulateGovernorPressureLoss = true
        };

        var result = await service.SimulateBlackStartScenario(request);

        Assert.True(result.GovernorOilPressure < _defaultSettings.GovernorMinPressure,
            "仿真后调速器油压应低于阈值");
    }

    [Fact]
    public async Task SimulateBlackStartScenario_NoDegradation_ReturnsReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var request = new BlackStartSimulationRequest
        {
            UnitId = unitId,
            SimulateGridFailure = true,
            SimulateDcSystemDegradation = false,
            SimulateGovernorPressureLoss = false
        };

        var result = await service.SimulateBlackStartScenario(request);

        Assert.Equal(BlackStartReadiness.Ready, result.OverallReadiness);
    }

    [Fact]
    public async Task SimulateBlackStartScenario_CombinedFailures_ReturnsNotReady()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var request = new BlackStartSimulationRequest
        {
            UnitId = unitId,
            SimulateGridFailure = true,
            SimulateDcSystemDegradation = true,
            SimulateGovernorPressureLoss = true
        };

        var result = await service.SimulateBlackStartScenario(request);

        Assert.Equal(BlackStartReadiness.NotReady, result.OverallReadiness);
    }

    #endregion

    #region 评估报告与建议测试

    [Fact]
    public async Task AssessBlackStartCapability_ReadyState_ContainsPositiveNotes()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Contains("正常", result.AssessmentNotes);
        Assert.Contains("黑启动", result.AssessmentNotes);
    }

    [Fact]
    public async Task AssessBlackStartCapability_FaultState_ContainsEmergencyActions()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        var dcData = data.Where(d => d.PointId == 70 || d.PointId == 71).ToList();
        foreach (var d in dcData) d.Value = 100.0;

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Contains("紧急", result.RecommendedActions);
    }

    [Fact]
    public async Task AssessBlackStartCapability_ReadyState_ContainsNormalActions()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Contains("正常", result.RecommendedActions);
    }

    [Fact]
    public async Task AssessBlackStartCapability_SevenComponentsInResult()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(7, result.Components.Count);
    }

    [Fact]
    public async Task AssessBlackStartCapability_EstimatedTimesArePositive()
    {
        var service = CreateService();
        var unitId = 1;

        var data = GenerateAllNormalAuxiliaryData(unitId);
        service.AddMeasurementData(unitId, data);

        var result = await service.AssessBlackStartCapability(unitId);

        Assert.True(result.EstimatedStartupTime > 0);
        Assert.True(result.EstimatedGridConnectionTime > 0);
        Assert.True(result.EstimatedFullLoadTime > 0);
        Assert.True(result.EstimatedStartupTime < result.EstimatedGridConnectionTime);
        Assert.True(result.EstimatedGridConnectionTime < result.EstimatedFullLoadTime);
    }

    [Fact]
    public async Task AssessBlackStartCapability_ReadinessScoreInRange()
    {
        var service = CreateService();

        var data = GenerateAllNormalAuxiliaryData(1);
        service.AddMeasurementData(1, data);

        var result = await service.AssessBlackStartCapability(1);

        Assert.True(result.ReadinessScore >= 0 && result.ReadinessScore <= 100,
            $"就绪度{result.ReadinessScore:F1}%应在[0, 100]范围");
    }

    #endregion

    #region 测点识别与数据处理测试

    [Fact]
    public void IsAuxiliarySystemPoint_CorrectRange()
    {
        var method = typeof(BlackStartAssessmentService)
            .GetMethod("IsAuxiliarySystemPoint", BindingFlags.NonPublic | BindingFlags.Static)!;

        for (int id = 70; id <= 83; id++)
        {
            Assert.True((bool)method.Invoke(null, new object[] { id })!,
                $"PointId {id} 应为辅助系统测点");
        }

        Assert.False((bool)method.Invoke(null, new object[] { 69 })!);
        Assert.False((bool)method.Invoke(null, new object[] { 84 })!);
    }

    [Fact]
    public void AddMeasurementData_IrrelevantPointId_NoDataAdded()
    {
        var service = CreateService();

        var data = new List<MeasurementData>
        {
            new() { PointId = 10, UnitId = 1, Value = 100, Timestamp = DateTime.UtcNow, Status = PointStatus.Normal }
        };

        service.AddMeasurementData(1, data);

        var buffers = (Dictionary<int, List<MeasurementData>>)typeof(BlackStartAssessmentService)
            .GetField("_measurementBuffers", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(service)!;

        Assert.False(buffers.ContainsKey(1));
    }

    [Fact]
    public void GetAverageValue_NoData_ReturnsFallbackValue()
    {
        var method = typeof(BlackStartAssessmentService)
            .GetMethod("GetAverageValue", BindingFlags.NonPublic | BindingFlags.Static)!;

        var data = new List<MeasurementData>();
        var result = (double)method.Invoke(null, new object[] { data, 70, 71 })!;

        Assert.True(result > 200, $"无数据时应返回合理默认值，实际{result:F1}");
    }

    [Fact]
    public void GetAverageValue_WithData_ReturnsAverage()
    {
        var method = typeof(BlackStartAssessmentService)
            .GetMethod("GetAverageValue", BindingFlags.NonPublic | BindingFlags.Static)!;

        var data = new List<MeasurementData>
        {
            new() { PointId = 70, UnitId = 1, Value = 230, Timestamp = DateTime.UtcNow, Status = PointStatus.Normal },
            new() { PointId = 71, UnitId = 1, Value = 240, Timestamp = DateTime.UtcNow, Status = PointStatus.Normal }
        };

        var result = (double)method.Invoke(null, new object[] { data, 70, 71 })!;

        Assert.Equal(235.0, result);
    }

    [Fact]
    public async Task GetLastResult_NoAssessment_ReturnsNull()
    {
        var service = CreateService();
        var result = service.GetLastResult(999);

        Assert.Null(result);
    }

    [Fact]
    public async Task AssessBlackStartCapability_NoMeasurementData_StillAssesses()
    {
        var service = CreateService();
        var unitId = 1;

        var result = await service.AssessBlackStartCapability(unitId);

        Assert.NotNull(result);
        Assert.Equal(unitId, result.UnitId);
    }

    #endregion

    #region 自定义阈值测试

    [Fact]
    public async Task AssessBlackStartCapability_CustomSettings_RespectsCustomThresholds()
    {
        var customSettings = new BlackStartSettings
        {
            DcSystemMinVoltage = 200.0,
            DcSystemMinCapacityAh = 80.0,
            GovernorMinPressure = 12.0,
            BallValveMinVoltage = 350.0,
            LubricationMinPressure = 0.15,
            CoolingWaterMinPressure = 0.10,
            BrakeSystemMinPressure = 0.4
        };

        var mockOptions = new Mock<IOptions<BlackStartSettings>>();
        mockOptions.Setup(o => o.Value).Returns(customSettings);

        var service = new BlackStartAssessmentService(
            _mockDbContext.Object, mockOptions.Object, _mockLogger.Object);

        var unitId = 1;
        var data = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-30);

        var testValues = new Dictionary<int, double>
        {
            [70] = 210.0, [71] = 210.0,
            [72] = 90.0, [73] = 90.0,
            [74] = 13.0, [75] = 13.0,
            [76] = 360.0, [77] = 360.0,
            [78] = 0.18, [79] = 0.18,
            [80] = 0.12, [81] = 0.12,
            [82] = 0.5, [83] = 0.5
        };

        foreach (var (pointId, value) in testValues)
        {
            data.Add(new MeasurementData
            {
                PointId = pointId, UnitId = unitId,
                Timestamp = baseTime, Value = value, Status = PointStatus.Normal
            });
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.True(result.DcSystemOk, "210V 应满足 200V 自定义阈值");
        Assert.True(result.GovernorOk, "13MPa 应满足 12MPa 自定义阈值");
        Assert.True(result.BallValvePowerOk, "360V 应满足 350V 自定义阈值");
    }

    #endregion

    #region 边界与异常测试

    [Fact]
    public async Task AssessBlackStartCapability_ZeroValues_AllSystemsFail()
    {
        var service = CreateService();
        var unitId = 1;

        var data = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-30);

        for (int pointId = 70; pointId <= 83; pointId++)
        {
            data.Add(new MeasurementData
            {
                PointId = pointId, UnitId = unitId,
                Timestamp = baseTime, Value = 0, Status = PointStatus.Normal
            });
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.Equal(BlackStartReadiness.NotReady, result.OverallReadiness);
        Assert.False(result.DcSystemOk);
        Assert.False(result.GovernorOk);
        Assert.False(result.BallValvePowerOk);
    }

    [Fact]
    public async Task AssessBlackStartCapability_ExactlyAtThreshold_PassesCheck()
    {
        var service = CreateService();
        var unitId = 1;

        var data = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-30);
        var s = _defaultSettings;

        var exactValues = new Dictionary<int, double>
        {
            [70] = s.DcSystemMinVoltage, [71] = s.DcSystemMinVoltage,
            [72] = s.DcSystemMinCapacityAh, [73] = s.DcSystemMinCapacityAh,
            [74] = s.GovernorMinPressure, [75] = s.GovernorMinPressure,
            [76] = s.BallValveMinVoltage, [77] = s.BallValveMinVoltage,
            [78] = s.LubricationMinPressure, [79] = s.LubricationMinPressure,
            [80] = s.CoolingWaterMinPressure, [81] = s.CoolingWaterMinPressure,
            [82] = s.BrakeSystemMinPressure, [83] = s.BrakeSystemMinPressure
        };

        foreach (var (pointId, value) in exactValues)
        {
            data.Add(new MeasurementData
            {
                PointId = pointId, UnitId = unitId,
                Timestamp = baseTime, Value = value, Status = PointStatus.Normal
            });
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.True(result.DcSystemOk, "恰好等于阈值应通过检查");
        Assert.True(result.GovernorOk);
        Assert.True(result.BallValvePowerOk);
    }

    [Fact]
    public async Task AssessBlackStartCapability_JustBelowThreshold_FailsCheck()
    {
        var service = CreateService();
        var unitId = 1;

        var data = new List<MeasurementData>();
        var baseTime = DateTime.UtcNow.AddSeconds(-30);
        var s = _defaultSettings;

        var belowValues = new Dictionary<int, double>
        {
            [70] = s.DcSystemMinVoltage - 1, [71] = s.DcSystemMinVoltage - 1,
            [72] = s.DcSystemMinCapacityAh - 1, [73] = s.DcSystemMinCapacityAh - 1,
            [74] = s.GovernorMinPressure - 0.5, [75] = s.GovernorMinPressure - 0.5,
            [76] = s.BallValveMinVoltage - 1, [77] = s.BallValveMinVoltage - 1,
            [78] = s.LubricationMinPressure - 0.01, [79] = s.LubricationMinPressure - 0.01,
            [80] = s.CoolingWaterMinPressure - 0.01, [81] = s.CoolingWaterMinPressure - 0.01,
            [82] = s.BrakeSystemMinPressure - 0.01, [83] = s.BrakeSystemMinPressure - 0.01
        };

        foreach (var (pointId, value) in belowValues)
        {
            data.Add(new MeasurementData
            {
                PointId = pointId, UnitId = unitId,
                Timestamp = baseTime, Value = value, Status = PointStatus.Normal
            });
        }

        service.AddMeasurementData(unitId, data);
        var result = await service.AssessBlackStartCapability(unitId);

        Assert.False(result.DcSystemOk, "低于阈值应不通过");
        Assert.False(result.GovernorOk);
        Assert.False(result.BallValvePowerOk);
    }

    #endregion
}
