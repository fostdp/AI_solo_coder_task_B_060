using Microsoft.AspNetCore.Mvc;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Controllers;

[ApiController]
[Route("api/[controller]")]
public class TorsionalVibrationController : ControllerBase
{
    private readonly TorsionalVibrationService _service;
    private readonly ILogger<TorsionalVibrationController> _logger;

    public TorsionalVibrationController(
        TorsionalVibrationService service,
        ILogger<TorsionalVibrationController> logger)
    {
        _service = service;
        _logger = logger;
    }

    [HttpGet("unit/{unitId}")]
    [ProducesResponseType(typeof(TorsionalVibrationResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<TorsionalVibrationResult>> GetCurrentStatus(int unitId)
    {
        var result = _service.GetLastResult(unitId);
        if (result == null)
        {
            result = await _service.AnalyzeTorsionalVibration(unitId);
        }
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/analyze")]
    [ProducesResponseType(typeof(TorsionalVibrationResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<TorsionalVibrationResult>> Analyze(int unitId)
    {
        var result = await _service.AnalyzeTorsionalVibration(unitId);
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/history")]
    [ProducesResponseType(typeof(List<TorsionalVibrationResult>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<TorsionalVibrationResult>>> GetHistory(
        int unitId, [FromQuery] int limit = 100)
    {
        var history = await _service.GetHistory(unitId, limit);
        return Ok(history);
    }

    [HttpGet("unit/{unitId}/life-prediction")]
    [ProducesResponseType(typeof(ShaftLifePrediction), StatusCodes.Status200OK)]
    public ActionResult<ShaftLifePrediction> GetLifePrediction(int unitId)
    {
        var prediction = _service.GetLifePrediction(unitId);
        return Ok(prediction);
    }

    [HttpGet("all")]
    [ProducesResponseType(typeof(List<TorsionalVibrationResult>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<TorsionalVibrationResult>>> GetAllUnitsStatus()
    {
        var results = new List<TorsionalVibrationResult>();
        for (int unitId = 1; unitId <= 4; unitId++)
        {
            var result = _service.GetLastResult(unitId);
            if (result == null)
            {
                result = await _service.AnalyzeTorsionalVibration(unitId);
            }
            results.Add(result);
        }
        return Ok(results);
    }

    [HttpGet("damage/all")]
    [ProducesResponseType(typeof(Dictionary<int, double>), StatusCodes.Status200OK)]
    public ActionResult<Dictionary<int, double>> GetAllCumulativeDamage()
    {
        var damage = _service.GetCumulativeDamage();
        return Ok(damage);
    }

    [HttpPost("unit/{unitId}/reset-damage")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult ResetCumulativeDamage(int unitId)
    {
        _service.ResetCumulativeDamage(unitId);
        _logger.LogInformation("Cumulative damage reset for unit {UnitId}", unitId);
        return Ok(new { Message = "Cumulative damage reset successfully" });
    }
}
