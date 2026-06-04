using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Modules;

public class TorsionalVibrationMonitor : BackgroundService
{
    private readonly ChannelHub _channelHub;
    private readonly TorsionalVibrationService _torsionalService;
    private readonly AlarmService _alarmService;
    private readonly ILogger<TorsionalVibrationMonitor> _logger;
    private readonly IConfiguration _configuration;

    public TorsionalVibrationMonitor(
        ChannelHub channelHub,
        TorsionalVibrationService torsionalService,
        AlarmService alarmService,
        ILogger<TorsionalVibrationMonitor> logger,
        IConfiguration configuration)
    {
        _channelHub = channelHub;
        _torsionalService = torsionalService;
        _alarmService = alarmService;
        _logger = logger;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Torsional Vibration Monitor starting...");

        var measurementReader = _channelHub.MeasurementBatchChannel.Reader;
        var transitionReader = _channelHub.TransitionDetectedChannel.Reader;
        var writer = _channelHub.TorsionalVibrationChannel.Writer;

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
                using var activity = Telemetry.TorsionalMonitorActivitySource.StartActivity("ProcessMeasurementBatch");

                try
                {
                    foreach (var unitGroup in batch.Measurements.GroupBy(m => m.UnitId))
                    {
                        _torsionalService.AddMeasurementData(unitGroup.Key, unitGroup);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing torsional vibration measurement data");
                }
            }

            if (completedTask == readTasks[1] && transitionReader.TryRead(out var transition))
            {
                using var activity = Telemetry.TorsionalMonitorActivitySource.StartActivity("AnalyzeTransitionTorsion");

                try
                {
                    _logger.LogInformation(
                        "Analyzing torsional vibration during transition: Unit {UnitId} {From} -> {To}",
                        transition.UnitId, transition.FromCondition, transition.ToCondition);

                    var result = await _torsionalService.AnalyzeTorsionalVibration(transition.UnitId);

                    if (result.Status == PointStatus.Alarm)
                    {
                        await writer.WriteAsync(new TorsionalVibrationEvent(
                            transition.UnitId, result), stoppingToken);

                        await GenerateTorsionalAlarm(result);

                        _logger.LogWarning(
                            "High torsional vibration during transition: Unit {UnitId}, Amplitude {Amplitude:F0} N·m",
                            transition.UnitId, result.TorqueOscillationAmplitude);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error analyzing torsional vibration during transition for unit {UnitId}", transition.UnitId);
                }
            }
        }

        await analysisTask;
        _logger.LogInformation("Torsional Vibration Monitor stopped");
    }

    private async Task RunPeriodicAnalysis(CancellationToken stoppingToken)
    {
        var analysisInterval = TimeSpan.FromSeconds(15);
        var unitCount = _configuration.GetValue<int>("Monitoring:UnitCount", 4);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(analysisInterval, stoppingToken);

                using var activity = Telemetry.TorsionalMonitorActivitySource.StartActivity("PeriodicTorsionalAnalysis");

                for (int unitId = 1; unitId <= unitCount; unitId++)
                {
                    try
                    {
                        var result = await _torsionalService.AnalyzeTorsionalVibration(unitId);

                        Telemetry.TorsionalAmplitude.Record(result.TorqueOscillationAmplitude,
                            new KeyValuePair<string, object?>("unit", unitId.ToString()));

                        if (result.Status >= PointStatus.Warning)
                        {
                            await _channelHub.TorsionalVibrationChannel.Writer.WriteAsync(
                                new TorsionalVibrationEvent(unitId, result), stoppingToken);

                            if (result.Status == PointStatus.Alarm)
                            {
                                await GenerateTorsionalAlarm(result);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in periodic torsional analysis for unit {UnitId}", unitId);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in periodic torsional analysis loop");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task GenerateTorsionalAlarm(TorsionalVibrationResult result)
    {
        var alarmLevel = result.Status switch
        {
            PointStatus.Alarm => AlarmLevel.L2,
            PointStatus.Warning => AlarmLevel.L1,
            _ => AlarmLevel.L1
        };

        var alarm = new AlarmEvent
        {
            UnitId = result.UnitId,
            PointId = 40,
            PointName = "轴系扭振",
            AlarmLevel = alarmLevel,
            AlarmType = "TorsionalVibration",
            Timestamp = DateTime.UtcNow,
            Description = $"轴系扭振幅值{result.TorqueOscillationAmplitude:F0}N·m，" +
                         $"扭矩比{result.TorqueRatio * 100:F1}%，" +
                         $"寿命损耗{result.LifeConsumptionPercent:F1}%",
            Value = result.TorqueOscillationAmplitude,
            Threshold = result.TorqueOscillationAmplitude / Math.Max(0.1, result.TorqueRatio) * 0.9,
            Unit = "N·m",
            IsActive = true,
            Acknowledged = false
        };

        await _alarmService.AddAlarm(alarm);

        var alarmEvent = new AlarmTriggeredEvent(alarm);
        await _channelHub.AlarmTriggeredChannel.Writer.WriteAsync(alarmEvent);
    }
}
