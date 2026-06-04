using Dapper;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;

namespace PumpedStorageMonitoring.Services;

public class AlarmService
{
    private readonly DatabaseContext _dbContext;
    private readonly MqttService _mqttService;
    private readonly IOptions<AlarmSettings> _settings;
    private readonly ILogger<AlarmService> _logger;

    private readonly Dictionary<int, DateTime> _pointAlarmStartTimes = new();
    private readonly Dictionary<int, DateTime> _pointTripStartTimes = new();
    private readonly Dictionary<int, bool> _activeLevel1Alarms = new();
    private readonly object _lock = new();

    public AlarmService(
        DatabaseContext dbContext,
        MqttService mqttService,
        IOptions<AlarmSettings> settings,
        ILogger<AlarmService> logger)
    {
        _dbContext = dbContext;
        _mqttService = mqttService;
        _settings = settings;
        _logger = logger;
    }

    public async Task ProcessPointMeasurements(List<MeasurementData> measurements)
    {
        var alarmPoints = measurements.Where(m => m.Status == PointStatus.Alarm).ToList();
        var tripPoints = new List<MeasurementData>();
        var level1ThresholdSec = _settings.Value.Level1ThresholdSec;
        var level3ThresholdMs = _settings.Value.Level3ThresholdMs;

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
                    if (duration >= level1ThresholdSec && !_activeLevel1Alarms.GetValueOrDefault(data.PointId))
                    {
                        _ = TriggerLevel1Alarm(data);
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
                        if (tripDuration >= level3ThresholdMs)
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
            await TriggerLevel3Alarm(tripPoint.UnitId, tripPoint.PointId);
        }
    }

    private bool IsTripCondition(int pointId, double value)
    {
        var tripConditions = _settings.Value.TripConditions;
        if (tripConditions == null || tripConditions.Count == 0)
        {
            return pointId >= 16 && pointId <= 19 && value > 0.15;
        }

        return tripConditions.Any(tc => tc.PointId == pointId && value > tc.Threshold);
    }

    public async Task TriggerLevel1Alarm(MeasurementData data)
    {
        _logger.LogWarning("Level 1 Alarm triggered for point {PointId}", data.PointId);

        var pointName = await GetPointName(data.PointId);
        var alarm = new AlarmEvent
        {
            UnitId = data.UnitId,
            PointId = data.PointId,
            PointName = pointName,
            Level = AlarmLevel.Level1,
            Description = $"测点 {pointName} 超限持续1秒",
            CurrentValue = data.Value,
            StartTime = data.Timestamp,
            IsActive = true,
            Acknowledged = false
        };

        await SaveAlarm(alarm);
        await _mqttService.PublishAlarm(alarm);
    }

    public async Task TriggerLevel2Alarm(int unitId, TransientAnalysisResult transientResult)
    {
        _logger.LogWarning("Level 2 Alarm triggered for unit {UnitId}", unitId);

        var alarm = new AlarmEvent
        {
            UnitId = unitId,
            Level = AlarmLevel.Level2,
            Description = "过渡过程指标不满足调节保证计算值",
            StartTime = DateTime.UtcNow,
            IsActive = true,
            Acknowledged = false
        };

        await SaveAlarm(alarm);
        await _mqttService.PublishAlarm(alarm);
    }

    public async Task TriggerLevel3Alarm(int unitId, int pointId)
    {
        _logger.LogError("Level 3 Alarm triggered for unit {UnitId}, point {PointId}", unitId, pointId);

        var pointName = await GetPointName(pointId);
        var alarm = new AlarmEvent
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

        await SaveAlarm(alarm);
        await _mqttService.PublishAlarm(alarm);
        await GenerateShutdownReport(unitId, alarm);
    }

    private async Task<string> GetPointName(int pointId)
    {
        using var connection = _dbContext.CreateConnection();
        return await connection.QueryFirstOrDefaultAsync<string>(@"
            SELECT name FROM measurement_points WHERE id = @PointId",
            new { PointId = pointId }) ?? "Unknown";
    }

    private async Task SaveAlarm(AlarmEvent alarm)
    {
        using var connection = _dbContext.CreateConnection();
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

        using var connection = _dbContext.CreateConnection();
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

    public async Task<List<AlarmEvent>> GetActiveAlarms(int? unitId = null)
    {
        using var connection = _dbContext.CreateConnection();
        var sql = @"SELECT * FROM alarm_events WHERE is_active = TRUE";
        if (unitId.HasValue)
        {
            sql += " AND unit_id = @UnitId";
        }
        sql += " ORDER BY start_time DESC";

        var alarms = await connection.QueryAsync<AlarmEvent>(sql, new { UnitId = unitId });
        return alarms.ToList();
    }

    public async Task<List<TransientAnalysisResult>> GetRecentTransientResults(int unitId)
    {
        using var connection = _dbContext.CreateConnection();
        var results = await connection.QueryAsync<TransientAnalysisResult>(@"
            SELECT * FROM transient_analysis_results
            WHERE unit_id = @UnitId
            ORDER BY analysis_time DESC
            LIMIT 10",
            new { UnitId = unitId });
        return results.ToList();
    }

    public async Task AcknowledgeAlarm(long alarmId)
    {
        using var connection = _dbContext.CreateConnection();
        await connection.ExecuteAsync(@"
            UPDATE alarm_events
            SET acknowledged = TRUE
            WHERE id = @AlarmId",
            new { AlarmId = alarmId });
    }

    public async Task ClearAlarm(long alarmId)
    {
        using var connection = _dbContext.CreateConnection();
        await connection.ExecuteAsync(@"
            UPDATE alarm_events
            SET is_active = FALSE, end_time = @EndTime
            WHERE id = @AlarmId",
            new { AlarmId = alarmId, EndTime = DateTime.UtcNow });
    }
}
