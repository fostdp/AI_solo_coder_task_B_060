using Xunit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Core.Models;
using CavitationMonitor;
using CavitationMonitor.Models;

namespace PumpedStorageMonitoring.Tests.ModuleTests;

public class CavitationMonitorModuleTests
{
    private readonly Mock<ILogger<CavitationAnalyzer>> _mockLogger;
    private readonly IOptions<CavitationSettings> _settings;

    public CavitationMonitorModuleTests()
    {
        _mockLogger = new Mock<ILogger<CavitationAnalyzer>>();
        _settings = Options.Create(new CavitationSettings
        {
            SamplingRate = 1000,
            AnalysisWindowSeconds = 2,
            HighFreqBandStartHz = 100,
            HighFreqBandEndHz = 500,
            LowLoadThresholdPct = 30,
            MidLoadThresholdPct = 70,
            VortexRopeFreqMinHz = 0.5,
            VortexRopeFreqMaxHz = 5.0,
            CavitationVortexRatioThreshold = 0.3,
            LowLoadFreqBoostFactor = 2.0,
            GuideVaneOpeningPointId = 20,
            PowerPointId = 42,
            RatedPowerMw = 300.0
        });
    }

    [Fact]
    public void CavitationAnalyzer_CanBeCreated()
    {
        var analyzer = new CavitationAnalyzer(_settings, _mockLogger.Object);
        Assert.NotNull(analyzer);
    }

    [Fact]
    public void CavitationAnalyzer_AddData_StoresData()
    {
        var analyzer = new CavitationAnalyzer(_settings, _mockLogger.Object);
        var testTime = DateTime.UtcNow;

        analyzer.AddData(1, new[]
        {
            new MeasurementData { UnitId = 1, PointId = 1, Value = 100, Timestamp = testTime }
        });

        var result = analyzer.GetLastResult(1);
        Assert.Null(result);
    }

    [Fact]
    public void CavitationAnalyzer_InsufficientData_ReturnsEmptyResult()
    {
        var analyzer = new CavitationAnalyzer(_settings, _mockLogger.Object);

        var result = analyzer.Analyze(1);

        Assert.NotNull(result);
        Assert.Equal(CavitationIntensityLevel.None, result.IntensityLevel);
        Assert.False(result.ExceedsThreshold);
    }

    [Fact]
    public void CavitationAnalyzer_WithOperatingData_DeterminesZone()
    {
        var analyzer = new CavitationAnalyzer(_settings, _mockLogger.Object);
        var testTime = DateTime.UtcNow;

        var testData = new List<MeasurementData>();
        for (int i = 0; i < 100; i++)
        {
            var t = testTime.AddSeconds(-i * 0.01);
            testData.Add(new MeasurementData { UnitId = 1, PointId = 1, Value = 10 + Math.Sin(i * 0.1), Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 3, Value = 5, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 20, Value = 15, Timestamp = t });
            testData.Add(new MeasurementData { UnitId = 1, PointId = 42, Value = 60, Timestamp = t });
        }

        analyzer.AddData(1, testData);
        var result = analyzer.Analyze(1);

        Assert.NotNull(result);
        Assert.True(result.OperatingZone == OperatingZone.LowLoad || result.OperatingZone == OperatingZone.MidLoad,
            $"Expected LowLoad or MidLoad, got {result.OperatingZone}");
    }
}
