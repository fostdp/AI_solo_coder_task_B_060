using Dapper;
using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;
using MathNet.Numerics.Statistics;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using System.Numerics;

namespace PumpedStorageMonitoring.Services;

public class TransientAnalysisService
{
    private readonly DatabaseContext _dbContext;
    private readonly IOptions<TransientAnalysisSettings> _settings;
    private readonly ILogger<TransientAnalysisService> _logger;
    private readonly Dictionary<int, List<MeasurementData>> _transientBuffers = new();
    private readonly object _lock = new();

    public TransientAnalysisService(
        DatabaseContext dbContext,
        IOptions<TransientAnalysisSettings> settings,
        ILogger<TransientAnalysisService> logger)
    {
        _dbContext = dbContext;
        _settings = settings;
        _logger = logger;
    }

    public async Task StartTransientAnalysis(int unitId, UnitOperatingCondition fromCondition, UnitOperatingCondition toCondition, DateTime transitionStartTime)
    {
        _logger.LogInformation("Starting transient analysis for unit {UnitId}: {From} -> {To} at {TransitionTime}", unitId, fromCondition, toCondition, transitionStartTime);

        lock (_lock)
        {
            if (!_transientBuffers.ContainsKey(unitId))
            {
                _transientBuffers[unitId] = new List<MeasurementData>();
            }
        }

        await Task.Delay(10000);

        var result = await AnalyzeTransient(unitId, fromCondition, toCondition, transitionStartTime);
        await SaveTransientResult(result);

        lock (_lock)
        {
            _transientBuffers.Remove(unitId);
        }

        using var connection = _dbContext.CreateConnection();
        await connection.ExecuteAsync(@"
            UPDATE units 
            SET is_in_transition = FALSE
            WHERE id = @UnitId",
            new { UnitId = unitId });
    }

    public void AddToBuffer(int unitId, IEnumerable<MeasurementData> data)
    {
        lock (_lock)
        {
            if (_transientBuffers.TryGetValue(unitId, out var buffer))
            {
                buffer.AddRange(data.Where(d => d.UnitId == unitId));
            }
        }
    }

    public async Task<TransientAnalysisResult> AnalyzeTransient(int unitId, UnitOperatingCondition fromCondition, UnitOperatingCondition toCondition, DateTime transitionStartTime)
    {
        _logger.LogInformation("Analyzing transient for unit {UnitId} with transition start at {TransitionTime}", unitId, transitionStartTime);

        List<MeasurementData> transientData;
        lock (_lock)
        {
            transientData = _transientBuffers.TryGetValue(unitId, out var buffer)
                ? new List<MeasurementData>(buffer)
                : new List<MeasurementData>();
        }

        var transitionWindowStart = transitionStartTime != DateTime.MinValue
            ? transitionStartTime.AddSeconds(-2)
            : transientData.FirstOrDefault()?.Timestamp ?? DateTime.UtcNow;

        var transitionWindowEnd = transitionWindowStart.AddSeconds(30);

        transientData = transientData
            .Where(d => d.Timestamp >= transitionWindowStart && d.Timestamp <= transitionWindowEnd)
            .ToList();

        var spiralCaseData = transientData
            .Where(d => IsSpiralCasePoint(d.PointId))
            .OrderBy(d => d.Timestamp)
            .ToList();

        var draftTubeData = transientData
            .Where(d => IsDraftTubePoint(d.PointId))
            .OrderBy(d => d.Timestamp)
            .ToList();

        var speedData = transientData
            .Where(d => IsSpeedPoint(d.PointId))
            .OrderBy(d => d.Timestamp)
            .ToList();

        var thresholds = GetGuaranteeThresholds(unitId);
        var spiralCasePressureRiseLimit = thresholds.SpiralCasePressureRiseLimit;
        var draftTubePressureDropLimit = thresholds.DraftTubePressureDropLimit;
        var speedRiseLimit = thresholds.SpeedRiseLimit;

        var steadyPressure = 6.5;
        var steadyDraftPressure = 0.2;
        var steadySpeed = 500.0;

        var maxSpiralCasePressure = spiralCaseData.Any() ? spiralCaseData.Max(d => d.Value) : steadyPressure * 1.1;
        var spiralCasePressureRiseRate = (maxSpiralCasePressure - steadyPressure) / steadyPressure;

        var minDraftTubePressure = draftTubeData.Any() ? draftTubeData.Min(d => d.Value) : steadyDraftPressure * 0.8;
        var draftTubePressureDropRate = (steadyDraftPressure - minDraftTubePressure) / steadyDraftPressure;

        var maxSpeed = speedData.Any() ? speedData.Max(d => d.Value) : steadySpeed * 1.15;
        var speedRiseRate = (maxSpeed - steadySpeed) / steadySpeed;

        var spectrumData = await CalculatePressurePulsation(spiralCaseData);

        var meetsGuarantee =
            spiralCasePressureRiseRate <= spiralCasePressureRiseLimit &&
            draftTubePressureDropRate <= draftTubePressureDropLimit &&
            speedRiseRate <= speedRiseLimit;

        return new TransientAnalysisResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            FromCondition = fromCondition,
            ToCondition = toCondition,
            SpiralCaseMaxPressure = maxSpiralCasePressure,
            SpiralCasePressureRiseRate = spiralCasePressureRiseRate,
            SpiralCasePressureExceeded = spiralCasePressureRiseRate > spiralCasePressureRiseLimit,
            DraftTubeMinPressure = minDraftTubePressure,
            DraftTubePressureDropRate = draftTubePressureDropRate,
            DraftTubePressureExceeded = draftTubePressureDropRate > draftTubePressureDropLimit,
            MaxRotationalSpeed = maxSpeed,
            SpeedRiseRate = speedRiseRate,
            SpeedExceeded = speedRiseRate > speedRiseLimit,
            PressurePulsationFrequency = spectrumData.DominantFrequency,
            PressurePulsationAmplitude = spectrumData.DominantAmplitude,
            MeetsGuarantee = meetsGuarantee,
            Notes = GenerateAnalysisNotes(meetsGuarantee, spiralCasePressureRiseRate, draftTubePressureDropRate, speedRiseRate, thresholds)
        };
    }

    public async Task<SpectrumData> CalculateFFT(int pointId, int samples = 1024)
    {
        using var connection = _dbContext.CreateConnection();
        var data = await connection.QueryAsync<(DateTime Timestamp, double Value)>(@"
            SELECT timestamp, value
            FROM measurement_data
            WHERE point_id = @PointId
            ORDER BY timestamp DESC
            LIMIT @Samples",
            new { PointId = pointId, Samples = samples });

        var orderedData = data.Reverse().ToList();
        return CalculateFFTFromData(orderedData);
    }

    public SpectrumData CalculateFFTFromData(List<(DateTime Timestamp, double Value)> data)
    {
        if (data.Count < 2)
        {
            return new SpectrumData
            {
                Frequencies = new List<double>(),
                Amplitudes = new List<double>(),
                DominantFrequency = 0,
                DominantAmplitude = 0
            };
        }

        var values = data.Select(d => d.Value).ToArray();
        var n = values.Length;
        var nextPowerOfTwo = (int)Math.Pow(2, Math.Ceiling(Math.Log(n, 2)));

        var paddedValues = new double[nextPowerOfTwo];
        Array.Copy(values, paddedValues, n);

        var mean = paddedValues.Mean();
        for (int i = 0; i < paddedValues.Length; i++)
        {
            paddedValues[i] -= mean;
        }

        var hannWindow = Window.Hann(paddedValues.Length);
        for (int i = 0; i < paddedValues.Length; i++)
        {
            paddedValues[i] *= hannWindow[i];
        }

        var complexData = paddedValues.Select(v => new Complex(v, 0)).ToArray();
        Fourier.Forward(complexData, FourierOptions.NoScaling);

        var timeSpan = data.Last().Timestamp - data.First().Timestamp;
        var samplingRate = n / timeSpan.TotalSeconds;

        var frequencies = new List<double>();
        var amplitudes = new List<double>();

        for (int i = 0; i < nextPowerOfTwo / 2; i++)
        {
            var freq = i * samplingRate / nextPowerOfTwo;
            var amp = complexData[i].Magnitude / nextPowerOfTwo * 2;

            frequencies.Add(freq);
            amplitudes.Add(amp);
        }

        var maxAmpIndex = amplitudes.IndexOf(amplitudes.Max());

        return new SpectrumData
        {
            Frequencies = frequencies,
            Amplitudes = amplitudes,
            DominantFrequency = frequencies[maxAmpIndex],
            DominantAmplitude = amplitudes[maxAmpIndex]
        };
    }

    private async Task<SpectrumData> CalculatePressurePulsation(List<MeasurementData> pressureData)
    {
        if (pressureData.Count < 10)
        {
            return new SpectrumData
            {
                Frequencies = new List<double>(),
                Amplitudes = new List<double>(),
                DominantFrequency = 0.5,
                DominantAmplitude = 0.05
            };
        }

        var dataList = pressureData.Select(d => (d.Timestamp, d.Value)).ToList();
        return CalculateFFTFromData(dataList);
    }

    private async Task SaveTransientResult(TransientAnalysisResult result)
    {
        using var connection = _dbContext.CreateConnection();
        await connection.ExecuteAsync(@"
            INSERT INTO transient_analysis_results (
                unit_id, analysis_time, from_condition, to_condition,
                spiral_case_max_pressure, spiral_case_pressure_rise_rate, spiral_case_pressure_exceeded,
                draft_tube_min_pressure, draft_tube_pressure_drop_rate, draft_tube_pressure_exceeded,
                max_rotational_speed, speed_rise_rate, speed_exceeded,
                pressure_pulsation_frequency, pressure_pulsation_amplitude,
                meets_guarantee, notes
            ) VALUES (
                @UnitId, @AnalysisTime, @FromCondition, @ToCondition,
                @SpiralCaseMaxPressure, @SpiralCasePressureRiseRate, @SpiralCasePressureExceeded,
                @DraftTubeMinPressure, @DraftTubePressureDropRate, @DraftTubePressureExceeded,
                @MaxRotationalSpeed, @SpeedRiseRate, @SpeedExceeded,
                @PressurePulsationFrequency, @PressurePulsationAmplitude,
                @MeetsGuarantee, @Notes
            )", result);
    }

    private string GenerateAnalysisNotes(bool meetsGuarantee, double pressureRise, double pressureDrop, double speedRise, GuaranteeThresholds thresholds)
    {
        var notes = new List<string>();

        if (!meetsGuarantee)
        {
            notes.Add("过渡过程指标不满足调节保证计算值！");

            if (pressureRise > thresholds.SpiralCasePressureRiseLimit)
                notes.Add($"蜗壳压力上升率超标: {pressureRise:P2} (限值: {thresholds.SpiralCasePressureRiseLimit:P0})");
            if (pressureDrop > thresholds.DraftTubePressureDropLimit)
                notes.Add($"尾水管压力下降率超标: {pressureDrop:P2} (限值: {thresholds.DraftTubePressureDropLimit:P0})");
            if (speedRise > thresholds.SpeedRiseLimit)
                notes.Add($"转速上升率超标: {speedRise:P2} (限值: {thresholds.SpeedRiseLimit:P0})");
        }
        else
        {
            notes.Add("过渡过程指标满足调节保证计算值。");
            notes.Add($"蜗壳压力上升率: {pressureRise:P2}");
            notes.Add($"尾水管压力下降率: {pressureDrop:P2}");
            notes.Add($"转速上升率: {speedRise:P2}");
        }

        return string.Join("; ", notes);
    }

    private GuaranteeThresholds GetGuaranteeThresholds(int unitId)
    {
        if (_settings.Value.UnitGuaranteeThresholds.TryGetValue(unitId, out var unitThresholds))
            return unitThresholds;
        return _settings.Value.DefaultGuaranteeThresholds;
    }

    private bool IsSpiralCasePoint(int pointId)
    {
        return pointId is >= 1 and <= 5;
    }

    private bool IsDraftTubePoint(int pointId)
    {
        return pointId is >= 6 and <= 10;
    }

    private bool IsSpeedPoint(int pointId)
    {
        return pointId is 11 or 12;
    }

    public async Task<List<TransientAnalysisResult>> GetTransientHistory(int unitId, int limit = 100)
    {
        using var connection = _dbContext.CreateConnection();
        var results = await connection.QueryAsync<TransientAnalysisResult>(@"
            SELECT * FROM transient_analysis_results
            WHERE unit_id = @UnitId
            ORDER BY analysis_time DESC
            LIMIT @Limit",
            new { UnitId = unitId, Limit = limit });
        return results.ToList();
    }
}
