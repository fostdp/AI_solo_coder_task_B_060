using Microsoft.AspNetCore.Mvc;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AlarmsController : ControllerBase
{
    private readonly AlarmService _alarmService;

    public AlarmsController(AlarmService alarmService)
    {
        _alarmService = alarmService;
    }

    [HttpGet]
    public async Task<ActionResult<List<AlarmEvent>>> GetActiveAlarms([FromQuery] int? unitId = null)
    {
        var alarms = await _alarmService.GetActiveAlarms(unitId);
        return Ok(alarms);
    }

    [HttpPost("{alarmId}/acknowledge")]
    public async Task<IActionResult> AcknowledgeAlarm(long alarmId)
    {
        await _alarmService.AcknowledgeAlarm(alarmId);
        return Ok();
    }

    [HttpPost("{alarmId}/clear")]
    public async Task<IActionResult> ClearAlarm(long alarmId)
    {
        await _alarmService.ClearAlarm(alarmId);
        return Ok();
    }
}
