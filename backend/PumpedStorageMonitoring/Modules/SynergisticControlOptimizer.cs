using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Modules;

public class SynergisticControlOptimizer : BackgroundService
{
    private readonly ChannelHub _channelHub;
    private readonly SynergisticControlService _controlService;
    private readonly ILogger<SynergisticControlOptimizer> _logger;
    private readonly IConfiguration _configuration;
    private readonly Dictionary<int, (UnitOperatingCondition From, UnitOperatingCondition To)> _pendingTransitions = new();
    private readonly object _lock = new();

    public SynergisticControlOptimizer(
        ChannelHub channelHub,
        SynergisticControlService controlService,
        ILogger<SynergisticControlOptimizer> logger,
        IConfiguration configuration)
    {
        _channelHub = channelHub;
        _controlService = controlService;
        _logger = logger;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Synergistic Control Optimizer starting...");

        var transitionReader = _channelHub.TransitionDetectedChannel.Reader;
        var transientCompletedReader = _channelHub.TransientAnalysisCompletedChannel.Reader;
        var writer = _channelHub.SynergisticControlChannel.Writer;

        var optimizationTask = RunPeriodicOptimization(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var readTasks = new List<Task<bool>>
            {
                transitionReader.WaitToReadAsync(stoppingToken).AsTask(),
                transientCompletedReader.WaitToReadAsync(stoppingToken).AsTask()
            };

            var completedTask = await Task.WhenAny(readTasks);

            if (completedTask.Result == false)
            {
                break;
            }

            if (completedTask == readTasks[0] && transitionReader.TryRead(out var transition))
            {
                using var activity = Telemetry.SynergisticControlActivitySource.StartActivity("HandleTransitionDetected");

                try
                {
                    _logger.LogInformation(
                        "Optimization request received: Unit {UnitId} {From} -> {To}",
                        transition.UnitId, transition.FromCondition, transition.ToCondition);

                    var optimizeTask = OptimizeAndPublish(
                        transition.UnitId,
                        transition.FromCondition,
                        transition.ToCondition,
                        stoppingToken);

                    _ = optimizeTask;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error handling transition detected for unit {UnitId}", transition.UnitId);
                }
            }

            if (completedTask == readTasks[1] && transientCompletedReader.TryRead(out var completed))
            {
                using var activity = Telemetry.SynergisticControlActivitySource.StartActivity("RecordHistoricalTransition");

                try
                {
                    await RecordHistoricalTransitionData(completed);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error recording historical transition for unit {UnitId}", completed.UnitId);
                }
            }
        }

        await optimizationTask;
        _logger.LogInformation("Synergistic Control Optimizer stopped");
    }

    private async Task OptimizeAndPublish(int unitId,
        UnitOperatingCondition fromCondition,
        UnitOperatingCondition toCondition,
        CancellationToken stoppingToken)
    {
        try
        {
            using var activity = Telemetry.SynergisticControlActivitySource.StartActivity("OptimizeSynergisticControl");
            activity?.SetTag("unitId", unitId);
            activity?.SetTag("fromCondition", fromCondition.ToString());
            activity?.SetTag("toCondition", toCondition.ToString());

            var startTime = DateTime.UtcNow;
            var result = await _controlService.OptimizeSynergisticControl(unitId, fromCondition, toCondition);

            var duration = (DateTime.UtcNow - startTime).TotalMilliseconds;
            Telemetry.OptimizationDuration.Record(duration);

            _logger.LogInformation(
                "Synergistic optimization complete: Unit {UnitId}, Fitness {Fitness:F3}, " +
                "BallValveDelay {BVDelay:F1}s, GuideVaneDelay {GVDelay:F1}s",
                unitId, result.FitnessScore,
                result.OptimalBallValveStartDelay, result.OptimalGuideVaneStartDelay);

            await _channelHub.SynergisticControlChannel.Writer.WriteAsync(
                new SynergisticControlAvailableEvent(
                    unitId, fromCondition, toCondition, result),
                stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error optimizing synergistic control for unit {UnitId}", unitId);
        }
    }

    private async Task RecordHistoricalTransitionData(TransientAnalysisCompletedEvent completed)
    {
        var result = completed.Result;

        var transitionStart = result.AnalysisTime.AddSeconds(-20);

        var historicalData = new HistoricalTransitionData
        {
            UnitId = result.UnitId,
            TransitionTime = result.AnalysisTime,
            FromCondition = result.FromCondition,
            ToCondition = result.ToCondition,
            BallValveStartTime = 0.0,
            BallValveDuration = 8.0,
            GuideVaneStartTime = 2.0,
            GuideVaneDuration = 12.0,
            ObservedPressureRise = result.SpiralCasePressureRiseRate,
            ObservedSpeedRise = result.SpeedRiseRate,
            ObservedTransitionTime = 25.0,
            MeetsGuarantee = result.MeetsGuarantee
        };

        await _controlService.RecordHistoricalTransition(historicalData);

        _logger.LogInformation(
            "Historical transition recorded: Unit {UnitId} {From} -> {To}, " +
            "PressureRise {PressureRise:P2}, SpeedRise {SpeedRise:P2}, MeetsGuarantee {Meets}",
            result.UnitId, result.FromCondition, result.ToCondition,
            result.SpiralCasePressureRiseRate, result.SpeedRiseRate, result.MeetsGuarantee);
    }

    private async Task RunPeriodicOptimization(CancellationToken stoppingToken)
    {
        var optimizationInterval = TimeSpan.FromMinutes(60);
        var unitCount = _configuration.GetValue<int>("Monitoring:UnitCount", 4);

        var transitionTypes = new[]
        {
            (From: UnitOperatingCondition.Shutdown, To: UnitOperatingCondition.Generating),
            (From: UnitOperatingCondition.Generating, To: UnitOperatingCondition.Shutdown),
            (From: UnitOperatingCondition.Shutdown, To: UnitOperatingCondition.Pumping),
            (From: UnitOperatingCondition.Pumping, To: UnitOperatingCondition.Shutdown)
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(optimizationInterval, stoppingToken);

                using var activity = Telemetry.SynergisticControlActivitySource.StartActivity("PeriodicOptimization");

                foreach (var (from, to) in transitionTypes)
                {
                    for (int unitId = 1; unitId <= unitCount; unitId++)
                    {
                        try
                        {
                            var result = await _controlService.OptimizeSynergisticControl(unitId, from, to);
                            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex,
                                "Error in periodic optimization: Unit {UnitId} {From} -> {To}",
                                unitId, from, to);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in periodic optimization loop");
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
        }
    }
}
