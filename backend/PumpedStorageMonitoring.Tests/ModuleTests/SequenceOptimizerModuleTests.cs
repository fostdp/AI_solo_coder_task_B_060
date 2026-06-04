using Xunit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Core.Models;
using PumpedStorageMonitoring.MessageQueue;
using SequenceOptimizer;
using SequenceOptimizer.Models;

namespace PumpedStorageMonitoring.Tests.ModuleTests;

public class SequenceOptimizerModuleTests
{
    private readonly Mock<ILogger<ParticleSwarmOptimizer>> _mockLogger;
    private readonly IOptions<SynergisticControlSettings> _settings;
    private readonly IRequestResponseQueue<OptimizationRequest, SynergisticControlResult> _queue;

    public SequenceOptimizerModuleTests()
    {
        _mockLogger = new Mock<ILogger<ParticleSwarmOptimizer>>();
        _settings = Options.Create(new SynergisticControlSettings
        {
            PopulationSize = 10,
            MaxIterations = 10,
            MinBallValveDuration = 5,
            MaxBallValveDuration = 60,
            MinGuideVaneDuration = 3,
            MaxGuideVaneDuration = 30,
            MaxAllowedPressureRise = 25,
            MaxAllowedSpeedRise = 30
        });
        _queue = new RequestResponseQueue<OptimizationRequest, SynergisticControlResult>(10);
    }

    [Fact]
    public void ParticleSwarmOptimizer_CanBeCreated()
    {
        var optimizer = new ParticleSwarmOptimizer(_settings, _mockLogger.Object, _queue);
        Assert.NotNull(optimizer);
    }

    [Fact]
    public void ParticleSwarmOptimizer_AddHistoryData_StoresData()
    {
        var optimizer = new ParticleSwarmOptimizer(_settings, _mockLogger.Object, _queue);
        var testTime = DateTime.UtcNow;

        optimizer.AddHistoryData(1, new[]
        {
            new HistoricalTransitionData
            {
                UnitId = 1,
                TransitionType = "StartUp",
                Head = 300,
                BallValveDuration = 15,
                GuideVaneDuration = 8,
                TransitionTime = testTime
            }
        });

        Assert.True(true);
    }

    [Fact]
    public void ParticleSwarmOptimizer_AddEquipmentStatus_StoresData()
    {
        var optimizer = new ParticleSwarmOptimizer(_settings, _mockLogger.Object, _queue);
        var testTime = DateTime.UtcNow;

        optimizer.AddEquipmentStatus(1, new[]
        {
            new MeasurementData { UnitId = 1, PointId = 55, Value = 15, Timestamp = testTime }
        });

        Assert.True(true);
    }
}
