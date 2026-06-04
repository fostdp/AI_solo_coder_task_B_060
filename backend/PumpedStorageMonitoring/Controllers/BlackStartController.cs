using Microsoft.AspNetCore.Mvc;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BlackStartController : ControllerBase
{
    private readonly BlackStartAssessmentService _service;
    private readonly ILogger<BlackStartController> _logger;

    public BlackStartController(
        BlackStartAssessmentService service,
        ILogger<BlackStartController> logger)
    {
        _service = service;
        _logger = logger;
    }

    [HttpGet("unit/{unitId}")]
    [ProducesResponseType(typeof(BlackStartAssessmentResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<BlackStartAssessmentResult>> GetCurrentAssessment(int unitId)
    {
        var result = _service.GetLastResult(unitId);
        if (result == null)
        {
            result = await _service.AssessBlackStartCapability(unitId);
        }
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/assess")]
    [ProducesResponseType(typeof(BlackStartAssessmentResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<BlackStartAssessmentResult>> Assess(int unitId)
    {
        var result = await _service.AssessBlackStartCapability(unitId);
        return Ok(result);
    }

    [HttpGet("unit/{unitId}/history")]
    [ProducesResponseType(typeof(List<BlackStartAssessmentResult>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<BlackStartAssessmentResult>>> GetHistory(
        int unitId, [FromQuery] int limit = 50)
    {
        var history = await _service.GetHistory(unitId, limit);
        return Ok(history);
    }

    [HttpGet("status/all")]
    [ProducesResponseType(typeof(List<UnitBlackStartStatus>), StatusCodes.Status200OK)]
    public ActionResult<List<UnitBlackStartStatus>> GetAllUnitsStatus()
    {
        var statuses = _service.GetAllUnitsStatus();
        return Ok(statuses);
    }

    [HttpPost("simulate")]
    [ProducesResponseType(typeof(BlackStartAssessmentResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<BlackStartAssessmentResult>> SimulateScenario(
        [FromBody] BlackStartSimulationRequest request)
    {
        _logger.LogInformation(
            "Black start simulation requested for unit {UnitId}: " +
            "GridFailure={GridFailure}, DcDegradation={DcDegradation}, GovernorPressureLoss={GovernorPressureLoss}",
            request.UnitId, request.SimulateGridFailure,
            request.SimulateDcSystemDegradation, request.SimulateGovernorPressureLoss);

        var result = await _service.SimulateBlackStartScenario(request);
        return Ok(result);
    }

    [HttpGet("components")]
    [ProducesResponseType(typeof(List<string>), StatusCodes.Status200OK)]
    public ActionResult<List<string>> GetComponents()
    {
        var components = new List<string>
        {
            "直流系统电压",
            "蓄电池容量",
            "调速器油压",
            "球阀操作电源",
            "润滑油压力",
            "冷却水压力",
            "制动系统压力"
        };
        return Ok(components);
    }

    [HttpGet("readiness-levels")]
    [ProducesResponseType(typeof(List<object>), StatusCodes.Status200OK)]
    public ActionResult<List<object>> GetReadinessLevels()
    {
        var levels = new List<object>
        {
            new { Level = BlackStartReadiness.NotReady, Name = "不具备", Color = "#ff0000",
                  Description = "关键系统存在故障，无法执行黑启动" },
            new { Level = BlackStartReadiness.PartiallyReady, Name = "部分具备", Color = "#ffff00",
                  Description = "关键系统正常，辅助系统存在预警" },
            new { Level = BlackStartReadiness.Ready, Name = "具备", Color = "#00ff00",
                  Description = "所有系统正常，可随时执行黑启动" }
        };
        return Ok(levels);
    }
}
