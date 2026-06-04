using Dapper;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;

namespace PumpedStorageMonitoring.Services;

public class DataStorageService
{
    private readonly DatabaseContext _dbContext;
    private readonly ILogger<DataStorageService> _logger;

    public DataStorageService(DatabaseContext dbContext, ILogger<DataStorageService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task InsertMeasurementData(IEnumerable<MeasurementData> dataList)
    {
        using var connection = _dbContext.CreateConnection();
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction();

        try
        {
            foreach (var data in dataList)
            {
                await connection.ExecuteAsync(@"
                    INSERT INTO measurement_data (point_id, unit_id, timestamp, value, status)
                    VALUES (@PointId, @UnitId, @Timestamp, @Value, @Status)",
                    new { data.PointId, data.UnitId, data.Timestamp, data.Value, data.Status },
                    transaction);
            }

            transaction.Commit();
        }
        catch (Exception ex)
        {
            transaction.Rollback();
            _logger.LogError(ex, "Error inserting measurement data");
            throw;
        }
    }

    public async Task<List<MeasurementPoint>> GetAllMeasurementPoints()
    {
        using var connection = _dbContext.CreateConnection();
        var points = await connection.QueryAsync<MeasurementPoint>(@"
            SELECT id, unit_id, name, tag, type, steady_state_value, 
                   warning_threshold, alarm_threshold, trip_threshold, 
                   unit, position_x, position_y, modbus_address, 
                   scaling_factor, offset
            FROM measurement_points
            ORDER BY unit_id, id");
        return points.ToList();
    }

    public async Task<List<MeasurementPoint>> GetMeasurementPointsByUnit(int unitId)
    {
        using var connection = _dbContext.CreateConnection();
        var points = await connection.QueryAsync<MeasurementPoint>(@"
            SELECT id, unit_id, name, tag, type, steady_state_value, 
                   warning_threshold, alarm_threshold, trip_threshold, 
                   unit, position_x, position_y, modbus_address, 
                   scaling_factor, offset
            FROM measurement_points
            WHERE unit_id = @UnitId
            ORDER BY id",
            new { UnitId = unitId });
        return points.ToList();
    }

    public async Task<List<PointCurrentValue>> GetCurrentValuesByUnit(int unitId)
    {
        using var connection = _dbContext.CreateConnection();
        var values = await connection.QueryAsync<dynamic>(@"
            SELECT 
                cv.point_id,
                cv.unit_id,
                cv.value,
                cv.timestamp,
                cv.status,
                mp.steady_state_value
            FROM current_values cv
            JOIN measurement_points mp ON cv.point_id = mp.id
            WHERE cv.unit_id = @UnitId",
            new { UnitId = unitId });

        return values.Select(v => new PointCurrentValue
        {
            PointId = v.point_id,
            UnitId = v.unit_id,
            Value = v.value,
            Timestamp = v.timestamp,
            Status = (PointStatus)v.status,
            DeviationPercent = Math.Abs((v.value - v.steady_state_value) / v.steady_state_value)
        }).ToList();
    }

    public async Task<List<Unit>> GetAllUnits()
    {
        using var connection = _dbContext.CreateConnection();
        var units = await connection.QueryAsync<Unit>(@"
            SELECT id, name, current_condition, target_condition, 
                   condition_change_time, is_in_transition
            FROM units
            ORDER BY id");
        return units.ToList();
    }

    public async Task UpdateUnitCondition(int unitId, UnitOperatingCondition condition, bool isInTransition)
    {
        using var connection = _dbContext.CreateConnection();
        await connection.ExecuteAsync(@"
            UPDATE units 
            SET current_condition = @Condition, 
                is_in_transition = @IsInTransition,
                condition_change_time = @ChangeTime
            WHERE id = @UnitId",
            new
            {
                UnitId = unitId,
                Condition = (int)condition,
                IsInTransition = isInTransition,
                ChangeTime = DateTime.UtcNow
            });
    }

    public async Task<WaveformData> GetWaveformData(int pointId, int minutes = 30)
    {
        using var connection = _dbContext.CreateConnection();
        var startTime = DateTime.UtcNow.AddMinutes(-minutes);
        
        var data = await connection.QueryAsync<(DateTime Timestamp, double Value)>(@"
            SELECT timestamp, value
            FROM measurement_data
            WHERE point_id = @PointId AND timestamp >= @StartTime
            ORDER BY timestamp",
            new { PointId = pointId, StartTime = startTime });

        var dataList = data.ToList();
        return new WaveformData
        {
            Timestamps = dataList.Select(d => d.Timestamp).ToList(),
            Values = dataList.Select(d => d.Value).ToList(),
            MinValue = dataList.Any() ? dataList.Min(d => d.Value) : 0,
            MaxValue = dataList.Any() ? dataList.Max(d => d.Value) : 0,
            AverageValue = dataList.Any() ? dataList.Average(d => d.Value) : 0
        };
    }
}
