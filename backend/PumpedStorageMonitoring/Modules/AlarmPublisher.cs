using System.Threading.Channels;
using Dapper;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Modules;

public class AlarmPublisher : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IOptions<AlarmSettings> _alarmSettings;
    private readonly IOptions<MqttSettings> _mqttSettings;
    private readonly ILogger<AlarmPublisher> _logger;
    private readonly ChannelHub _channelHub;
    private readonly MqttService _mqttService;

    private readonly Dictionary<int, DateTime> _pointAlarmStartTimes = new();
    private readonly Dictionary<int, DateTime> _pointTripStartTimes = new();
    private readonly Dictionary<int, bool> _activeLevel1Alarms = new();
    private readonly object _lock = new();

    public AlarmPublisher(
        IServiceProvider serviceProvider,
        IOptions<AlarmSettings> alarmSettings,
        IOptions<MqttSettings> mqttSettings,
        ILogger<AlarmPublisher> logger,
        ChannelHub channelHub,
        MqttService mqttService)
    {
        _serviceProvider = serviceProvider;
        _alarmSettings = alarmSettings;
        _mqttSettings = mqttSettings;
        _logger = logger;
        _channelHub = channelHub;
        _mqttService = mqttService;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Alarm Publisher starting");

        using var scope = _serviceProvider.CreateScope();
        try
        {
            await _mqttService.ConnectAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect MQTT service on startup");
        }

        var measurementTask = ProcessMeasurementBatches(stoppingToken);
        var transientTask = ProcessTransientAnalysisResults(stoppingToken);
        var alarmPublishTask = ProcessAlarmTriggers(stoppingToken);

        await Task.WhenAll(measurementTask, transientTask, alarmPublishTask);

        _logger.LogInformation("Alarm Publisher stopping");
    }

    private async Task ProcessMeasurementBatches(CancellationToken stoppingToken)
    {
        var reader = _channelHub.MeasurementBatchChannel.Reader;
        var alarmWriter = _channelHub.AlarmTriggeredChannel.Writer;

        while (await reader.WaitToReadAsync(stoppingToken))
        {
            while (reader.TryRead(out var batch))
            {
                try
                {
                    var alarms = EvaluatePointAlarms(batch.Measurements);
                    foreach (var alarm in alarms)
                    {
                        await alarmWriter.WriteAsync(new AlarmTriggeredEvent(alarm), stoppingToken);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error evaluating point alarms");
                }
            }
        }

        alarmWriter.Complete();
    }

    private async Task ProcessTransientAnalysisResults(CancellationToken stoppingToken)
    {
        var reader = _channelHub.TransientAnalysisCompletedChannel.Reader;
        var alarmWriter = _channelHub.AlarmTriggeredChannel.Writer;

        while (await reader.WaitToReadAsync(stoppingToken))
        {
            while (reader.TryRead(out var completedEvent))
            {
                try
                {
                    if (!completedEvent.Result.MeetsGuarantee)
                    {
                        var alarm = await CreateLevel2Alarm(completedEvent.UnitId, completedEvent.Result);
                        await alarmWriter.WriteAsync(new AlarmTriggeredEvent(alarm), stoppingToken);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing transient analysis result for unit {UnitId}", completedEvent.UnitId);
                }
            }
        }
    }

    private async Task ProcessAlarmTriggers(CancellationToken stoppingToken)
    {
        var reader = _channelHub.AlarmTriggeredChannel.Reader;

        while (await reader.WaitToReadAsync(stoppingToken))
        {
            while (reader.TryRead(out var alarmEvent))
            {
                try
                {
                    await ProcessAlarm(alarmEvent.Alarm);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing alarm");
                }
            }
        }
    }

    private List<AlarmEvent> EvaluatePointAlarms(List<MeasurementData> measurements)
    {
        var alarmPoints = measurements.Where(m => m.Status == PointStatus.Alarm).ToList();
        var tripPoints = new List<MeasurementData>();
        var triggeredAlarms = new List<AlarmEvent>();
        var settings = _alarmSettings.Value;

        lock (_lock)
        {
            foreach (var data in alarmPoints)
            {
                if (!_pointAlarmStartTimes.ContainsKey(data.PointId))
                {
                    _pointAlarmStartTimes[data.PointId] = data.Timestamp;
                }
                else
                {
                    var duration = (data.Timestamp - _pointAlarmStartTimes[data.PointId]).TotalSeconds;
                    if (duration >= settings.Level1ThresholdSec && !_activeLevel1Alarms.GetValueOrDefault(data.PointId))
                    {
                        var alarm = CreateLevel1Alarm(data).GetAwaiter().GetResult();
                        triggeredAlarms.Add(alarm);
                        _activeLevel1Alarms[data.PointId] = true;
                    }
                }

                if (IsTripCondition(data.PointId, data.Value))
                {
                    if (!_pointTripStartTimes.ContainsKey(data.PointId))
                    {
                        _pointTripStartTimes[data.PointId] = data.Timestamp;
                    }
                    else
                    {
                        var tripDuration = (data.Timestamp - _pointTripStartTimes[data.PointId]).TotalMilliseconds;
                        if (tripDuration >= settings.Level3ThresholdMs)
                        {
                            tripPoints.Add(data);
                        }
                    }
                }
                else
                {
                    _pointTripStartTimes.Remove(data.PointId);
                }
            }

            var clearedPoints = _pointAlarmStartTimes.Keys
                .Where(pid => !alarmPoints.Any(ap => ap.PointId == pid))
                .ToList();

            foreach (var pid in clearedPoints)
            {
                _pointAlarmStartTimes.Remove(pid);
                _activeLevel1Alarms.Remove(pid);
            }
        }

        foreach (var tripPoint in tripPoints)
        {
            var alarm = CreateLevel3Alarm(tripPoint.UnitId, tripPoint.PointId).GetAwaiter().GetResult();
            triggeredAlarms.Add(alarm);
        }

        return triggeredAlarms;
    }

    private async Task ProcessAlarm(AlarmEvent alarm)
    {
        _logger.LogWarning("Processing {Level} alarm for unit {UnitId}, point {PointId}",
            alarm.Level, alarm.UnitId, alarm.PointId);

        await SaveAlarm(alarm);

        try
        {
            await _mqttService.PublishAlarm(alarm);
            Telemetry.MqttPublished.Add(1);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish alarm via MQTT");
            Telemetry.MqttPublishErrors.Add(1);
        }

        Telemetry.AlarmsTriggered.Add(1,
            new KeyValuePair<string, object?>("level", alarm.Level.ToString()));

        if (alarm.Level == AlarmLevel.Level3)
        {
            await GenerateShutdownReport(alarm.UnitId, alarm);
        }
    }

    private async Task<AlarmEvent> CreateLevel1Alarm(MeasurementData data)
    {
        _logger.LogWarning("Level 1 Alarm triggered for point {PointId}", data.PointId);

        var pointName = await GetPointName(data.PointId);
        return new AlarmEvent
        {
            UnitId = data.UnitId,
            PointId = data.PointId,
            PointName = pointName,
            Level = AlarmLevel.Level1,
            Description = $"测点 {pointName} 超限持续{_alarmSettings.Value.Level1ThresholdSec}秒",
            CurrentValue = data.Value,
            StartTime = data.Timestamp,
            IsActive = true,
            Acknowledged = false
        };
    }

    private async Task<AlarmEvent> CreateLevel2Alarm(int unitId, TransientAnalysisResult transientResult)
    {
        _logger.LogWarning("Level 2 Alarm triggered for unit {UnitId}", unitId);

        return new AlarmEvent
        {
            UnitId = unitId,
            Level = AlarmLevel.Level2,
            Description = "过渡过程指标不满足调节保证计算值",
            StartTime = DateTime.UtcNow,
            IsActive = true,
            Acknowledged = false
        };
    }

    private async Task<AlarmEvent> CreateLevel3Alarm(int unitId, int pointId)
    {
        _logger.LogError("Level 3 Alarm triggered for unit {UnitId}, point {PointId}", unitId, pointId);

        var pointName = await GetPointName(pointId);
        return new AlarmEvent
        {
            UnitId = unitId,
            PointId = pointId,
            PointName = pointName,
            Level = AlarmLevel.Level3,
            Description = $"机组振动超过跳机值",
            StartTime = DateTime.UtcNow,
            IsActive = true,
            Acknowledged = false
        };
    }

    private static bool IsTripCondition(int pointId, double value)
    {
        return pointId >= 16 && pointId <= 19 && value > 0.15;
    }

    private async Task<string> GetPointName(int pointId)
    {
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        using var connection = dbContext.CreateConnection();
        return await connection.QueryFirstOrDefaultAsync<string>(@"
            SELECT name FROM measurement_points WHERE id = @PointId",
            new { PointId = pointId }) ?? "Unknown";
    }

    private async Task SaveAlarm(AlarmEvent alarm)
    {
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        using var connection = dbContext.CreateConnection();
        alarm.Id = await connection.QuerySingleAsync<long>(@"
            INSERT INTO alarm_events (
                unit_id, point_id, point_name, level, description,
                current_value, threshold_value, start_time, is_active, acknowledged
            ) VALUES (
                @UnitId, @PointId, @PointName, @Level, @Description,
                @CurrentValue, @ThresholdValue, @StartTime, @IsActive, @Acknowledged
            ) RETURNING id", alarm);
    }

    private async Task GenerateShutdownReport(int unitId, AlarmEvent triggerAlarm)
    {
        var reportContent = await GenerateShutdownReportContent(unitId, triggerAlarm);

        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        using var connection = dbContext.CreateConnection();
        var reportId = await connection.QuerySingleAsync<long>(@"
            INSERT INTO shutdown_reports (unit_id, generated_time, trigger_reason, report_content)
            VALUES (@UnitId, @GeneratedTime, @TriggerReason, @ReportContent)
            RETURNING id",
            new
            {
                UnitId = unitId,
                GeneratedTime = DateTime.UtcNow,
                TriggerReason = triggerAlarm.Description,
                ReportContent = reportContent
            });

        await connection.ExecuteAsync(@"
            INSERT INTO shutdown_report_alarms (report_id, alarm_id)
            VALUES (@ReportId, @AlarmId)",
            new { ReportId = reportId, AlarmId = triggerAlarm.Id });

        _logger.LogInformation("Shutdown report generated: ReportId {ReportId}", reportId);
    }

    private async Task<string> GenerateShutdownReportContent(int unitId, AlarmEvent triggerAlarm)
    {
        var relatedAlarms = await GetActiveAlarms(unitId);
        var transientHistory = await GetRecentTransientResults(unitId);

        var report = $@"
=== 停机报告 ===
机组编号: {unitId}
生成时间: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC

触发原因: {triggerAlarm.Description}

--- 相关告警 ---
{string.Join(Environment.NewLine, relatedAlarms.Select(a => $"{a.Level}: {a.Description} ({a.StartTime:yyyy-MM-dd HH:mm:ss})"))}

--- 最近过渡过程分析 ---
{string.Join(Environment.NewLine, transientHistory.Take(5).Select(t =>
    $"{t.AnalysisTime:yyyy-MM-dd HH:mm:ss} - {t.FromCondition} -> {t.ToCondition}: {(t.MeetsGuarantee ? "合格" : "不合格")}"))}

--- 建议措施 ---
1. 立即停机检查
2. 检查振动传感器校准
3. 检查轴承状态
4. 分析振动频谱数据
";
        return report;
    }

    private async Task<List<AlarmEvent>> GetActiveAlarms(int? unitId = null)
    {
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        using var connection = dbContext.CreateConnection();
        var sql = @"SELECT * FROM alarm_events WHERE is_active = TRUE";
        if (unitId.HasValue)
        {
            sql += " AND unit_id = @UnitId";
        }
        sql += " ORDER BY start_time DESC";

        var alarms = await connection.QueryAsync<AlarmEvent>(sql, new { UnitId = unitId });
        return alarms.ToList();
    }

    private async Task<List<TransientAnalysisResult>> GetRecentTransientResults(int unitId)
    {
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        using var connection = dbContext.CreateConnection();
        var results = await connection.QueryAsync<TransientAnalysisResult>(@"
            SELECT * FROM transient_analysis_results
            WHERE unit_id = @UnitId
            ORDER BY analysis_time DESC
            LIMIT 10",
            new { UnitId = unitId });
        return results.ToList();
    }
}
