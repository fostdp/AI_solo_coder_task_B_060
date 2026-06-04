using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Modules;

public class BlackStartEvaluator : BackgroundService
{
    private readonly ChannelHub _channelHub;
    private readonly BlackStartAssessmentService _assessmentService;
    private readonly ILogger<BlackStartEvaluator> _logger;
    private readonly IConfiguration _configuration;
    private readonly Dictionary<int, BlackStartReadiness> _lastStatus = new();
    private readonly object _lock = new();

    public BlackStartEvaluator(
        ChannelHub channelHub,
        BlackStartAssessmentService assessmentService,
        ILogger<BlackStartEvaluator> logger,
        IConfiguration configuration)
    {
        _channelHub = channelHub;
        _assessmentService = assessmentService;
        _logger = logger;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Black Start Evaluator starting...");

        var measurementReader = _channelHub.MeasurementBatchChannel.Reader;

        var evaluationTask = RunPeriodicEvaluation(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            if (await measurementReader.WaitToReadAsync(stoppingToken))
            {
                while (measurementReader.TryRead(out var batch))
                {
                    using var activity = Telemetry.BlackStartAssessmentActivitySource.StartActivity("ProcessMeasurements");

                    try
                    {
                        foreach (var unitGroup in batch.Measurements.GroupBy(m => m.UnitId))
                        {
                            _assessmentService.AddMeasurementData(unitGroup.Key, unitGroup);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error processing black start measurement data");
                    }
                }
            }
            else
            {
                break;
            }
        }

        await evaluationTask;
        _logger.LogInformation("Black Start Evaluator stopped");
    }

    private async Task RunPeriodicEvaluation(CancellationToken stoppingToken)
    {
        var evaluationInterval = TimeSpan.FromMinutes(2);
        var unitCount = _configuration.GetValue<int>("Monitoring:UnitCount", 4);

        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var activity = Telemetry.BlackStartAssessmentActivitySource.StartActivity("PeriodicBlackStartEvaluation");

                for (int unitId = 1; unitId <= unitCount; unitId++)
                {
                    try
                    {
                        var result = await _assessmentService.AssessBlackStartCapability(unitId);

                        Telemetry.BlackStartReadiness.Record(result.ReadinessScore,
                            new KeyValuePair<string, object?>("unit", unitId.ToString()));

                        CheckStatusChange(unitId, result.OverallReadiness, result.ReadinessScore);

                        _logger.LogInformation(
                            "Black Start Assessment: Unit {UnitId}, Status {Status}, Score {Score:F1}%",
                            unitId, result.OverallReadiness, result.ReadinessScore);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in black start assessment for unit {UnitId}", unitId);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in periodic black start evaluation loop");
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }

            try
            {
                await Task.Delay(evaluationInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void CheckStatusChange(int unitId, BlackStartReadiness newStatus, double score)
    {
        lock (_lock)
        {
            if (!_lastStatus.TryGetValue(unitId, out var oldStatus))
            {
                _lastStatus[unitId] = newStatus;
                return;
            }

            if (oldStatus != newStatus)
            {
                _lastStatus[unitId] = newStatus;

                _logger.LogInformation(
                    "Black Start Status Changed: Unit {UnitId}, {OldStatus} -> {NewStatus}, Score {Score:F1}%",
                    unitId, oldStatus, newStatus, score);

                var changeEvent = new BlackStartStatusChangedEvent(unitId, newStatus, score);
                _channelHub.BlackStartStatusChannel.Writer.TryWrite(changeEvent);
            }
        }
    }
}
