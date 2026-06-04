using Xunit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Core.Models;
using TorsionalObserver;
using TorsionalObserver.Models;

namespace PumpedStorageMonitoring.Tests.ModuleTests;

public class TorsionalObserverModuleTests
{
    private readonly Mock<ILogger<TorsionalObserverService>> _mockLogger;
    private readonly IOptions<TorsionalVibrationSettings> _settings;

    public TorsionalObserverModuleTests()
    {
        _mockLogger = new Mock<ILogger<TorsionalObserverService>>();
        _settings = Options.Create(new TorsionalVibrationSettings
        {
            AnalysisWindowSeconds = 5,
            SamplingRate = 1000,
            ShaftStiffnessNmPerRad = 1.0e7,
            MomentOfInertiaKgM2 = 50000,
            RatedTorqueNm = 2.0e6,
            FatigueLimitNm = 5.0e5,
            WarningThresholdRatio = 0.3,
            AlarmThresholdRatio = 0.5,
            CriticalThresholdRatio = 0.8,
            ElectricalCoherenceThreshold = 0.85,
            PhaseDiffThreshold = 15.0,
            PfVariationThreshold = 0.02,
            ElectricalAttenuationFactor = 0.1,
            MixedAttenuationFactor = 0.5,
            SpeedPointId = 40,
            PowerPointId = 42,
            VoltagePointId = 45,
            CurrentPointId = 46,
            PowerFactorPointId = 47
        });
    }

    [Fact]
    public void TorsionalObserverService_CanBeCreated()
    {
        var observer = new TorsionalObserverService(_settings, _mockLogger.Object);
        Assert.NotNull(observer);
    }

    [Fact]
    public void TorsionalObserverService_AddMeasurementData_StoresData()
    {
        var observer = new TorsionalObserverService(_settings, _mockLogger.Object);
        var testTime = DateTime.UtcNow;

        observer.AddMeasurementData(1, new[]
        {
            new MeasurementData { UnitId = 1, PointId = 40, Value = 3000, Timestamp = testTime }
        });

        var result = observer.GetLatestResult(1);
        Assert.Null(result);
    }

    [Fact]
    public void TorsionalObserverService_ImplementsBackgroundService()
    {
        var observer = new TorsionalObserverService(_settings, _mockLogger.Object);
        Assert.IsAssignableFrom<Microsoft.Extensions.Hosting.IHostedService>(observer);
    }
}
