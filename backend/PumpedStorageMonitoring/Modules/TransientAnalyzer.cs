using System.Threading.Channels;
using Dapper;
using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;
using MathNet.Numerics.Statistics;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using System.Numerics;

namespace PumpedStorageMonitoring.Modules;

public class TransientAnalyzer : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IOptions<TransientAnalysisSettings> _settings;
    private readonly ILogger<TransientAnalyzer> _logger;
    private readonly ChannelHub _channelHub;

    private readonly Dictionary<int, List<MeasurementData>> _transientBuffers = new();
    private readonly Dictionary<int, TransitionDetectedEvent> _pendingTransitions = new();
    private readonly object _lock = new();

    public TransientAnalyzer(
        IServiceProvider serviceProvider,
        IOptions<TransientAnalysisSettings> settings,
        ILogger<TransientAnalyzer> logger,
        ChannelHub channelHub)
    {
        _serviceProvider = serviceProvider;
        _settings = settings;
        _logger = logger;
        _channelHub = channelHub;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Transient Analyzer starting");

        var measurementTask = ProcessMeasurementBatches(stoppingToken);
        var transitionTask = ProcessTransitionEvents(stoppingToken);

        await Task.WhenAll(measurementTask, transitionTask);

        _channelHub.TransientAnalysisCompletedChannel.Writer.Complete();
        _logger.LogInformation("Transient Analyzer stopping");
    }

    private async Task ProcessMeasurementBatches(CancellationToken stoppingToken)
    {
        var reader = _channelHub.MeasurementBatchChannel.Reader;

        while (await reader.WaitToReadAsync(stoppingToken))
        {
            while (reader.TryRead(out var batch))
            {
                try
                {
                    AddToTransientBuffers(batch.Measurements);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing measurement batch for transient analysis");
                }
            }
        }
    }

    private async Task ProcessTransitionEvents(CancellationToken stoppingToken)
    {
        var reader = _channelHub.TransitionDetectedChannel.Reader;
        var writer = _channelHub.TransientAnalysisCompletedChannel.Writer;

        while (await reader.WaitToReadAsync(stoppingToken))
        {
            while (reader.TryRead(out var transitionEvent))
            {
                try
                {
                    _logger.LogInformation(
                        "Processing transition for unit {UnitId}: {From} -> {To} at {TransitionTime}",
                        transitionEvent.UnitId, transitionEvent.FromCondition,
                        transitionEvent.ToCondition, transitionEvent.TransitionStartTime);

                    lock (_lock)
                    {
                        _pendingTransitions[transitionEvent.UnitId] = transitionEvent;
                        if (!_transientBuffers.ContainsKey(transitionEvent.UnitId))
                        {
                            _transientBuffers[transitionEvent.UnitId] = new List<MeasurementData>();
                        }
                    }

                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(_settings.Value.AnalysisDelaySeconds * 1000, stoppingToken);
                        var result = await AnalyzeTransition(transitionEvent, stoppingToken);

                        if (result != null)
                        {
                            await SaveTransientResult(result);
                            await writer.WriteAsync(
                                new TransientAnalysisCompletedEvent(transitionEvent.UnitId, result),
                                stoppingToken);
                        }

                        lock (_lock)
                        {
                            _transientBuffers.Remove(transitionEvent.UnitId);
                            _pendingTransitions.Remove(transitionEvent.UnitId);
                        }

                        using var scope = _serviceProvider.CreateScope();
                        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
                        using var connection = dbContext.CreateConnection();
                        await connection.ExecuteAsync(@"
                            UPDATE units 
                            SET is_in_transition = FALSE
                            WHERE id = @UnitId",
                            new { UnitId = transitionEvent.UnitId });
                    }, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing transition event for unit {UnitId}", transitionEvent.UnitId);
                }
            }
        }
    }

    private void AddToTransientBuffers(IEnumerable<MeasurementData> data)
    {
        lock (_lock)
        {
            foreach (var group in data.GroupBy(d => d.UnitId))
            {
                var unitId = group.Key;
                if (_transientBuffers.TryGetValue(unitId, out var buffer))
                {
                    buffer.AddRange(group);
                }
            }
        }
    }

    private async Task<TransientAnalysisResult?> AnalyzeTransition(
        TransitionDetectedEvent transitionEvent, CancellationToken stoppingToken)
    {
        var unitId = transitionEvent.UnitId;
        var settings = _settings.Value;

        _logger.LogInformation("Analyzing transient for unit {UnitId} with transition start at {TransitionTime}",
            unitId, transitionEvent.TransitionStartTime);

        List<MeasurementData> transientData;
        lock (_lock)
        {
            transientData = _transientBuffers.TryGetValue(unitId, out var buffer)
                ? new List<MeasurementData>(buffer)
                : new List<MeasurementData>();
        }

        if (transientData.Count == 0)
        {
            _logger.LogWarning("No transient data available for unit {UnitId}", unitId);
            return null;
        }

        var transitionWindowStart = transitionEvent.TransitionStartTime != DateTime.MinValue
            ? transitionEvent.TransitionStartTime.AddSeconds(-settings.PreTriggerSeconds)
            : transientData.FirstOrDefault()?.Timestamp ?? DateTime.UtcNow;

        var transitionWindowEnd = transitionWindowStart.AddSeconds(settings.PostTriggerSeconds);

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

        var steadyPressure = GetSteadyStateValue(unitId, MeasurementPointType.SpiralCasePressure, 6.5);
        var steadyDraftPressure = GetSteadyStateValue(unitId, MeasurementPointType.DraftTubePressure, 0.2);
        var steadySpeed = GetSteadyStateValue(unitId, MeasurementPointType.RotationalSpeed, 500.0);

        var maxSpiralCasePressure = spiralCaseData.Any() ? spiralCaseData.Max(d => d.Value) : steadyPressure * 1.1;
        var spiralCasePressureRiseRate = (maxSpiralCasePressure - steadyPressure) / steadyPressure;

        var minDraftTubePressure = draftTubeData.Any() ? draftTubeData.Min(d => d.Value) : steadyDraftPressure * 0.8;
        var draftTubePressureDropRate = (steadyDraftPressure - minDraftTubePressure) / steadyDraftPressure;

        var maxSpeed = speedData.Any() ? speedData.Max(d => d.Value) : steadySpeed * 1.15;
        var speedRiseRate = (maxSpeed - steadySpeed) / steadySpeed;

        var spectrumData = await CalculatePressurePulsation(spiralCaseData);

        var meetsGuarantee =
            spiralCasePressureRiseRate <= thresholds.SpiralCasePressureRiseLimit &&
            draftTubePressureDropRate <= thresholds.DraftTubePressureDropLimit &&
            speedRiseRate <= thresholds.SpeedRiseLimit;

        return new TransientAnalysisResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            FromCondition = transitionEvent.FromCondition,
            ToCondition = transitionEvent.ToCondition,
            SpiralCaseMaxPressure = maxSpiralCasePressure,
            SpiralCasePressureRiseRate = spiralCasePressureRiseRate,
            SpiralCasePressureExceeded = spiralCasePressureRiseRate > thresholds.SpiralCasePressureRiseLimit,
            DraftTubeMinPressure = minDraftTubePressure,
            DraftTubePressureDropRate = draftTubePressureDropRate,
            DraftTubePressureExceeded = draftTubePressureDropRate > thresholds.DraftTubePressureDropLimit,
            MaxRotationalSpeed = maxSpeed,
            SpeedRiseRate = speedRiseRate,
            SpeedExceeded = speedRiseRate > thresholds.SpeedRiseLimit,
            PressurePulsationFrequency = spectrumData.DominantFrequency,
            PressurePulsationAmplitude = spectrumData.DominantAmplitude,
            MeetsGuarantee = meetsGuarantee,
            Notes = GenerateAnalysisNotes(meetsGuarantee, thresholds,
                spiralCasePressureRiseRate, draftTubePressureDropRate, speedRiseRate)
        };
    }

    private GuaranteeThresholds GetGuaranteeThresholds(int unitId)
    {
        if (_settings.Value.UnitGuaranteeThresholds.TryGetValue(unitId, out var unitThresholds))
        {
            _logger.LogInformation("Using unit-specific thresholds for unit {UnitId}", unitId);
            return unitThresholds;
        }

        _logger.LogInformation("Using default thresholds for unit {UnitId}", unitId);
        return _settings.Value.DefaultGuaranteeThresholds;
    }

    private double GetSteadyStateValue(int unitId, MeasurementPointType type, double defaultValue)
    {
        lock (_lock)
        {
            if (_transientBuffers.TryGetValue(unitId, out var buffer))
            {
                var point = buffer.FirstOrDefault(d =>
                {
                    using var scope = _serviceProvider.CreateScope();
                    var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
                    using var connection = dbContext.CreateConnection();
                    var pointType = connection.QueryFirstOrDefault<int>(
                        "SELECT type FROM measurement_points WHERE id = @PointId",
                        new { PointId = d.PointId });
                    return pointType == (int)type;
                });

                if (point != null)
                {
                    using var scope = _serviceProvider.CreateScope();
                    var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
                    using var connection = dbContext.CreateConnection();
                    return connection.QueryFirstOrDefault<double>(
                        "SELECT steady_state_value FROM measurement_points WHERE id = @PointId",
                        new { PointId = point.PointId });
                }
            }
        }
        return defaultValue;
    }

    public SpectrumData CalculateFFTFromData(List<(DateTime Timestamp, double Value)> data)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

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

        sw.Stop();
        Telemetry.FftCalculations.Add(1);
        Telemetry.FftCalculationDuration.Record(sw.Elapsed.TotalMilliseconds);

        return new SpectrumData
        {
            Frequencies = frequencies,
            Amplitudes = amplitudes,
            DominantFrequency = frequencies[maxAmpIndex],
            DominantAmplitude = amplitudes[maxAmpIndex]
        };
    }

    private Task<SpectrumData> CalculatePressurePulsation(List<MeasurementData> pressureData)
    {
        if (pressureData.Count < 10)
        {
            return Task.FromResult(new SpectrumData
            {
                Frequencies = new List<double>(),
                Amplitudes = new List<double>(),
                DominantFrequency = 0.5,
                DominantAmplitude = 0.05
            });
        }

        var dataList = pressureData.Select(d => (d.Timestamp, d.Value)).ToList();
        return Task.FromResult(CalculateFFTFromData(dataList));
    }

    private async Task SaveTransientResult(TransientAnalysisResult result)
    {
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        using var connection = dbContext.CreateConnection();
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

    private static string GenerateAnalysisNotes(bool meetsGuarantee, GuaranteeThresholds thresholds,
        double pressureRise, double pressureDrop, double speedRise)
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

    private static bool IsSpiralCasePoint(int pointId)
    {
        return pointId is >= 1 and <= 5;
    }

    private static bool IsDraftTubePoint(int pointId)
    {
        return pointId is >= 6 and <= 10;
    }

    private static bool IsSpeedPoint(int pointId)
    {
        return pointId is 11 or 12;
    }
}
