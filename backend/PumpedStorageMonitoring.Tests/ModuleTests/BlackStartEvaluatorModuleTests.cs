using Xunit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Core.Models;
using BlackStartEvaluator;
using BlackStartEvaluator.Models;

namespace PumpedStorageMonitoring.Tests.ModuleTests;

public class BlackStartEvaluatorModuleTests
{
    private readonly Mock<ILogger<BlackStartEvaluatorService>> _mockLogger;
    private readonly IOptions<BlackStartSettings> _settings;

    public BlackStartEvaluatorModuleTests()
    {
        _mockLogger = new Mock<ILogger<BlackStartEvaluatorService>>();
        _settings = Options.Create(new BlackStartSettings
        {
            DcSystemMinVoltage = 220.0,
            DcSystemMinCapacityAh = 100.0,
            GovernorMinPressure = 15.0,
            BallValveMinVoltage = 380.0,
            LubricationMinPressure = 0.2,
            CoolingWaterMinPressure = 0.15,
            BrakeSystemMinPressure = 0.6,
            BatteryNominalResistanceMohm = 5.0,
            BatteryNominalCapacityAh = 200.0,
            BatteryResistanceWarningThreshold = 8.0,
            BatteryResistanceFaultThreshold = 12.0,
            BatteryOptimalTemperatureC = 25.0,
            DcVoltagePointId = 70,
            DcCapacityPointId = 72,
            DcDischargeCurrentPointId = 84,
            BatteryTempPointId = 85,
            DischargePulseAmperage = 50.0
        });
    }

    [Fact]
    public void BlackStartEvaluatorService_CanBeCreated()
    {
        var evaluator = new BlackStartEvaluatorService(_settings, _mockLogger.Object);
        Assert.NotNull(evaluator);
    }

    [Fact]
    public void BlackStartEvaluatorService_AddMeasurementData_StoresData()
    {
        var evaluator = new BlackStartEvaluatorService(_settings, _mockLogger.Object);
        var testTime = DateTime.UtcNow;

        evaluator.AddMeasurementData(1, new[]
        {
            new MeasurementData { UnitId = 1, PointId = 70, Value = 230, Timestamp = testTime }
        });

        var result = evaluator.GetLastResult(1);
        Assert.Null(result);
    }

    [Fact]
    public void BlackStartEvaluatorService_Assess_WithFullData_ReturnsResult()
    {
        var evaluator = new BlackStartEvaluatorService(_settings, _mockLogger.Object);
        var testTime = DateTime.UtcNow;

        var testData = new List<MeasurementData>();
        for (int i = 0; i < 10; i++)
        {
            var t = testTime.AddSeconds(-i);
            testData.Add(new MeasurementData { UnitId = 1, PointId = 70, Value = 235, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 72, Value = 180, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 74, Value = 18, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 76, Value = 400, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 78, Value = 0.3, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 80, Value = 0.25, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 82, Value = 0.8, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 84, Value = 10, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 85, Value = 25, Timestamp = t });
        }

        evaluator.AddMeasurementData(1, testData);
        var result = evaluator.Assess(1);

        Assert.NotNull(result);
        Assert.Equal(1, result.UnitId);
        Assert.NotNull(result.BatteryHealth);
        Assert.True(result.ReadinessScore >= 0);
        Assert.True(result.ReadinessScore <= 100);
    }

    [Fact]
    public void BlackStartEvaluatorService_BatteryHealthCalculation_ProducesValidResults()
    {
        var evaluator = new BlackStartEvaluatorService(_settings, _mockLogger.Object);
        var testTime = DateTime.UtcNow;

        var testData = new List<MeasurementData>();
        for (int i = 0; i < 10; i++)
        {
            var t = testTime.AddSeconds(-i);
            testData.Add(new MeasurementData { UnitId = 1, PointId = 70, Value = 230, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 72, Value = 150, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 74, Value = 16, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 76, Value = 390, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 78, Value = 0.25, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 80, Value = 0.2, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 82, Value = 0.7, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 84, Value = 0, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 85, Value = 20, Timestamp = t });
        }

        evaluator.AddMeasurementData(1, testData);
        var result = evaluator.Assess(1);

        Assert.NotNull(result.BatteryHealth);
        Assert.True(result.BatteryHealth.InternalResistance >= _settings.Value.BatteryNominalResistanceMohm * 0.5);
        Assert.True(result.BatteryHealth.InternalResistance <= 50.0);
        Assert.True(result.BatteryHealth.AgingFactor <= 1.0);
        Assert.True(result.BatteryHealth.AgingFactor >= 0.3);
        Assert.True(result.BatteryHealth.HealthScore >= 0);
        Assert.True(result.BatteryHealth.HealthScore <= 100);
    }

    [Fact]
    public void BlackStartEvaluatorService_Simulation_WorksCorrectly()
    {
        var evaluator = new BlackStartEvaluatorService(_settings, _mockLogger.Object);
        var testTime = DateTime.UtcNow;

        var testData = new List<MeasurementData>();
        for (int i = 0; i < 10; i++)
        {
            var t = testTime.AddSeconds(-i);
            testData.Add(new MeasurementData { UnitId = 1, PointId = 70, Value = 235, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 72, Value = 180, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 74, Value = 18, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 76, Value = 400, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 78, Value = 0.3, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 80, Value = 0.25, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 82, Value = 0.8, Timestamp = t });
        }

        evaluator.AddMeasurementData(1, testData);
        var normalResult = evaluator.Assess(1);

        var degradedResult = evaluator.Assess(1, new BlackStartSimulationRequest
        {
            UnitId = 1,
            SimulateDcSystemDegradation = true
        });

        Assert.NotNull(normalResult);
        Assert.NotNull(degradedResult);
        Assert.True(degradedResult.DcSystemCapacity <= normalResult.DcSystemCapacity,
            "模拟退化后容量应小于正常容量");
    }
}
