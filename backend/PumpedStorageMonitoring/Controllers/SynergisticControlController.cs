using Microsoft.AspNetCore.Mvc;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SynergisticControlController : ControllerBase
{
    private readonly SynergisticControlService _service;
    private readonly ILogger<SynergisticControlController> _logger;

    public SynergisticControlController(
        SynergisticControlService service,
        ILogger<SynergisticControlController> logger)
    {
        _service = service;
        _logger = logger;
    }

    [HttpGet("unit/{unitId}/optimize")]
    [ProducesResponseType(typeof(SynergisticControlResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<SynergisticControlResult>> OptimizeControl(
        int unitId,
        [FromQuery] UnitOperatingCondition fromCondition,
        [FromQuery] UnitOperatingCondition toCondition)
    {
        var result = await _service.OptimizeSynergisticControl(unitId, fromCondition, toCondition);
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/latest")]
    [ProducesResponseType(typeof(SynergisticControlResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<SynergisticControlResult> GetLatestOptimization(int unitId)
    {
        var result = _service.GetLastResult(unitId);
        if (result == null)
        {
            return NotFound("No optimization result available");
        }
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/gantt")]
    [ProducesResponseType(typeof(List<GanttTask>), StatusCodes.Status200OK)]
    public ActionResult<List<GanttTask>> GetGanttChart(int unitId)
    {
        var gantt = _service.GenerateGanttChart(unitId);
        return Ok(gantt);
    }

    [HttpGet("unit/{unitId}/history")]
    [ProducesResponseType(typeof(List<HistoricalTransitionData>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<HistoricalTransitionData>>> GetHistoricalTransitions(
        int unitId, [FromQuery] int limit = 100)
    {
        var history = await _service.LoadHistoricalData(unitId);
        return Ok(history.Take(limit).ToList());
    }

    [HttpPost("unit/{unitId}/record")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> RecordHistoricalTransition(
        int unitId, [FromBody] HistoricalTransitionData data)
    {
        data.UnitId = unitId;
        data.TransitionTime = DateTime.UtcNow;
        await _service.RecordHistoricalTransition(data);
        return Ok();
    }

    [HttpGet("optimization-types")]
    [ProducesResponseType(typeof(List<object>), StatusCodes.Status200OK)]
    public ActionResult<List<object>> GetOptimizationTypes()
    {
        var types = new List<object>
        {
            new { From = UnitOperatingCondition.Shutdown, To = UnitOperatingCondition.Generating,
                  Description = "停机 -> 发电" },
            new { From = UnitOperatingCondition.Generating, To = UnitOperatingCondition.Shutdown,
                  Description = "发电 -> 停机" },
            new { From = UnitOperatingCondition.Shutdown, To = UnitOperatingCondition.Pumping,
                  Description = "停机 -> 抽水" },
            new { From = UnitOperatingCondition.Pumping, To = UnitOperatingCondition.Shutdown,
                  Description = "抽水 -> 停机" },
            new { From = UnitOperatingCondition.Generating, To = UnitOperatingCondition.Pumping,
                  Description = "发电 -> 抽水" },
            new { From = UnitOperatingCondition.Pumping, To = UnitOperatingCondition.Generating,
                  Description = "抽水 -> 发电" }
        };
        return Ok(types);
    }
}
