using Microsoft.AspNetCore.Mvc;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MeasurementController : ControllerBase
{
    private readonly DataStorageService _dataStorageService;
    private readonly TransientAnalysisService _transientAnalysisService;

    public MeasurementController(
        DataStorageService dataStorageService,
        TransientAnalysisService transientAnalysisService)
    {
        _dataStorageService = dataStorageService;
        _transientAnalysisService = transientAnalysisService;
    }

    [HttpGet("points")]
    public async Task<ActionResult<List<MeasurementPoint>>> GetAllPoints()
    {
        var points = await _dataStorageService.GetAllMeasurementPoints();
        return Ok(points);
    }

    [HttpGet("waveform/{pointId}")]
    public async Task<ActionResult<WaveformData>> GetWaveform(int pointId, [FromQuery] int minutes = 30)
    {
        var waveform = await _dataStorageService.GetWaveformData(pointId, minutes);
        return Ok(waveform);
    }

    [HttpGet("spectrum/{pointId}")]
    public async Task<ActionResult<SpectrumData>> GetSpectrum(int pointId, [FromQuery] int samples = 1024)
    {
        var spectrum = await _transientAnalysisService.CalculateFFT(pointId, samples);
        return Ok(spectrum);
    }
}
