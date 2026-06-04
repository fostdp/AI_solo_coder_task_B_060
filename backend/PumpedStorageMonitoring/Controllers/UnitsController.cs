using Microsoft.AspNetCore.Mvc;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Controllers;

[ApiController]
[Route("api/[controller]")]
public class UnitsController : ControllerBase
{
    private readonly DataStorageService _dataStorageService;
    private readonly AlarmService _alarmService;
    private readonly TransientAnalysisService _transientAnalysisService;

    public UnitsController(
        DataStorageService dataStorageService,
        AlarmService alarmService,
        TransientAnalysisService transientAnalysisService)
    {
        _dataStorageService = dataStorageService;
        _alarmService = alarmService;
        _transientAnalysisService = transientAnalysisService;
    }

    [HttpGet]
    public async Task<ActionResult<List<Unit>>> GetAllUnits()
    {
        var units = await _dataStorageService.GetAllUnits();
        return Ok(units);
    }

    [HttpGet("{unitId}/status")]
    public async Task<ActionResult<UnitStatus>> GetUnitStatus(int unitId)
    {
        var units = await _dataStorageService.GetAllUnits();
        var unit = units.FirstOrDefault(u => u.Id == unitId);
        if (unit == null)
        {
            return NotFound();
        }

        var currentValues = await _dataStorageService.GetCurrentValuesByUnit(unitId);
        var activeAlarms = await _alarmService.GetActiveAlarms(unitId);

        var status = new UnitStatus
        {
            UnitId = unit.Id,
            UnitName = unit.Name,
            CurrentCondition = unit.CurrentCondition,
            IsInTransition = unit.IsInTransition,
            AlarmCount = activeAlarms.Count(a => a.Level == AlarmLevel.Level1 || a.Level == AlarmLevel.Level2 || a.Level == AlarmLevel.Level3),
            WarningCount = currentValues.Count(v => v.Status == PointStatus.Warning),
            CurrentValues = currentValues
        };

        return Ok(status);
    }

    [HttpGet("{unitId}/points")]
    public async Task<ActionResult<List<MeasurementPoint>>> GetUnitPoints(int unitId)
    {
        var points = await _dataStorageService.GetMeasurementPointsByUnit(unitId);
        return Ok(points);
    }

    [HttpGet("{unitId}/current-values")]
    public async Task<ActionResult<List<PointCurrentValue>>> GetUnitCurrentValues(int unitId)
    {
        var values = await _dataStorageService.GetCurrentValuesByUnit(unitId);
        return Ok(values);
    }

    [HttpGet("{unitId}/alarms")]
    public async Task<ActionResult<List<AlarmEvent>>> GetUnitAlarms(int unitId)
    {
        var alarms = await _alarmService.GetActiveAlarms(unitId);
        return Ok(alarms);
    }

    [HttpGet("{unitId}/transient-history")]
    public async Task<ActionResult<List<TransientAnalysisResult>>> GetTransientHistory(int unitId, [FromQuery] int limit = 100)
    {
        var history = await _transientAnalysisService.GetTransientHistory(unitId, limit);
        return Ok(history);
    }
}
