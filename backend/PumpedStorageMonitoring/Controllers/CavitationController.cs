using Microsoft.AspNetCore.Mvc;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CavitationController : ControllerBase
{
    private readonly CavitationMonitoringService _service;
    private readonly ILogger<CavitationController> _logger;

    public CavitationController(
        CavitationMonitoringService service,
        ILogger<CavitationController> logger)
    {
        _service = service;
        _logger = logger;
    }

    [HttpGet("unit/{unitId}")]
    [ProducesResponseType(typeof(CavitationMonitoringResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<CavitationMonitoringResult>> GetCurrentStatus(int unitId)
    {
        var result = _service.GetLastResult(unitId);
        if (result == null)
        {
            result = await _service.AnalyzeCavitation(unitId);
        }
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/analyze")]
    [ProducesResponseType(typeof(CavitationMonitoringResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<CavitationMonitoringResult>> Analyze(int unitId)
    {
        var result = await _service.AnalyzeCavitation(unitId);
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/history")]
    [ProducesResponseType(typeof(List<CavitationMonitoringResult>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<CavitationMonitoringResult>>> GetHistory(
        int unitId, [FromQuery] int limit = 100)
    {
        var history = await _service.GetHistory(unitId, limit);
        return Ok(history);
    }

    [HttpGet("unit/{unitId}/bubble-cloud")]
    [ProducesResponseType(typeof(BubbleCloudAnimationState), StatusCodes.Status200OK)]
    public ActionResult<BubbleCloudAnimationState> GetBubbleCloudState(int unitId)
    {
        var state = _service.GetBubbleCloudState(unitId);
        return Ok(state);
    }

    [HttpGet("all")]
    [ProducesResponseType(typeof(List<CavitationMonitoringResult>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<CavitationMonitoringResult>>> GetAllUnitsStatus()
    {
        var results = new List<CavitationMonitoringResult>();
        for (int unitId = 1; unitId <= 4; unitId++)
        {
            var result = _service.GetLastResult(unitId);
            if (result == null)
            {
                result = await _service.AnalyzeCavitation(unitId);
            }
            results.Add(result);
        }
        return Ok(results);
    }
}
