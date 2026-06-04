using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Modules;

public class CavitationMonitor : BackgroundService
{
    private readonly ChannelHub _channelHub;
    private readonly CavitationMonitoringService _cavitationService;
    private readonly ILogger<CavitationMonitor> _logger;
    private readonly IConfiguration _configuration;

    public CavitationMonitor(
        ChannelHub channelHub,
        CavitationMonitoringService cavitationService,
        ILogger<CavitationMonitor> logger,
        IConfiguration configuration)
    {
        _channelHub = channelHub;
        _cavitationService = cavitationService;
        _logger = logger;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Cavitation Monitor starting...");

        var measurementReader = _channelHub.MeasurementBatchChannel.Reader;
        var transitionReader = _channelHub.TransitionDetectedChannel.Reader;
        var writer = _channelHub.CavitationDetectedChannel.Writer;

        var analysisTask = RunPeriodicAnalysis(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var readTasks = new List<Task<bool>>
            {
                measurementReader.WaitToReadAsync(stoppingToken).AsTask(),
                transitionReader.WaitToReadAsync(stoppingToken).AsTask()
            };

            var completedTask = await Task.WhenAny(readTasks);

            if (completedTask.Result == false)
            {
                break;
            }

            if (completedTask == readTasks[0] && measurementReader.TryRead(out var batch))
            {
                using var activity = Telemetry.CavitationMonitorActivitySource.StartActivity("ProcessMeasurementBatch");

                try
                {
                    foreach (var unitGroup in batch.Measurements.GroupBy(m => m.UnitId))
                    {
                        _cavitationService.AddPressureData(unitGroup.Key, unitGroup);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing cavitation measurement data");
                }
            }

            if (completedTask == readTasks[1] && transitionReader.TryRead(out var transition))
            {
                using var activity = Telemetry.CavitationMonitorActivitySource.StartActivity("AnalyzeTransitionCavitation");

                try
                {
                    _logger.LogInformation(
                        "Analyzing cavitation during transition: Unit {UnitId} {From} -> {To}",
                        transition.UnitId, transition.FromCondition, transition.ToCondition);

                    var result = await _cavitationService.AnalyzeCavitation(transition.UnitId);

                    if (result.IntensityLevel >= CavitationIntensityLevel.Moderate)
                    {
                        await writer.WriteAsync(new CavitationDetectedEvent(
                            transition.UnitId, result), stoppingToken);

                        _logger.LogWarning(
                            "Cavitation detected during transition: Unit {UnitId}, Level {Level}, Intensity {Intensity:F4}",
                            transition.UnitId, result.IntensityLevel, result.CavitationIntensity);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error analyzing cavitation during transition for unit {UnitId}", transition.UnitId);
                }
            }
        }

        await analysisTask;
        _logger.LogInformation("Cavitation Monitor stopped");
    }

    private async Task RunPeriodicAnalysis(CancellationToken stoppingToken)
    {
        var analysisInterval = TimeSpan.FromSeconds(30);
        var unitCount = _configuration.GetValue<int>("Monitoring:UnitCount", 4);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(analysisInterval, stoppingToken);

                using var activity = Telemetry.CavitationMonitorActivitySource.StartActivity("PeriodicCavitationAnalysis");

                for (int unitId = 1; unitId <= unitCount; unitId++)
                {
                    try
                    {
                        var result = await _cavitationService.AnalyzeCavitation(unitId);

                        Telemetry.CavitationIntensity.Record(result.CavitationIntensity,
                            new KeyValuePair<string, object?>("unit", unitId.ToString()));

                        if (result.ExceedsThreshold)
                        {
                            await _channelHub.CavitationDetectedChannel.Writer.WriteAsync(
                                new CavitationDetectedEvent(unitId, result), stoppingToken);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in periodic cavitation analysis for unit {UnitId}", unitId);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in periodic cavitation analysis loop");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
