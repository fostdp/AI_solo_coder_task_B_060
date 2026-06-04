using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Core.Models;
using PumpedStorageMonitoring.MessageQueue;
using SequenceOptimizer.Models;

namespace SequenceOptimizer;

public interface ISequenceOptimizer
{
    Task<SynergisticControlResult> OptimizeAsync(OptimizationRequest request, CancellationToken cancellationToken = default);
    void AddHistoryData(int unitId, IEnumerable<HistoricalTransitionData> data);
    void AddEquipmentStatus(int unitId, IEnumerable<MeasurementData> data);
}

public class ParticleSwarmOptimizer : BackgroundService, ISequenceOptimizer
{
    private readonly IOptions<SynergisticControlSettings> _settings;
    private readonly ILogger<ParticleSwarmOptimizer> _logger;
    private readonly IRequestResponseQueue<OptimizationRequest, SynergisticControlResult> _optimizationQueue;
    private readonly Dictionary<int, List<HistoricalTransitionData>> _historyBuffers = new();
    private readonly Dictionary<int, List<MeasurementData>> _equipmentBuffers = new();
    private readonly object _lock = new();

    public ParticleSwarmOptimizer(
        IOptions<SynergisticControlSettings> settings,
        ILogger<ParticleSwarmOptimizer> logger,
        IRequestResponseQueue<OptimizationRequest, SynergisticControlResult> optimizationQueue)
    {
        _settings = settings;
        _logger = logger;
        _optimizationQueue = optimizationQueue;
    }

    public Task<SynergisticControlResult> OptimizeAsync(OptimizationRequest request, CancellationToken cancellationToken = default)
    {
        return _optimizationQueue.SendRequestAsync(request, TimeSpan.FromSeconds(30), cancellationToken);
    }

    public void AddHistoryData(int unitId, IEnumerable<HistoricalTransitionData> data)
    {
        lock (_lock)
        {
            if (!_historyBuffers.ContainsKey(unitId))
                _historyBuffers[unitId] = new List<HistoricalTransitionData>();
            _historyBuffers[unitId].AddRange(data);
        }
    }

    public void AddEquipmentStatus(int unitId, IEnumerable<MeasurementData> data)
    {
        lock (_lock)
        {
            if (!_equipmentBuffers.ContainsKey(unitId))
                _equipmentBuffers[unitId] = new List<MeasurementData>();
            _equipmentBuffers[unitId].AddRange(data);
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return _optimizationQueue.StartProcessingAsync(ProcessOptimizationRequest, stoppingToken);
    }

    private async Task<SynergisticControlResult> ProcessOptimizationRequest(
        OptimizationRequest request, CancellationToken cancellationToken)
    {
        var settings = _settings.Value;
        var target = request.Target ?? new OptimizationTarget();

        List<HistoricalTransitionData> historyData;
        List<MeasurementData> equipmentData;

        lock (_lock)
        {
            historyData = _historyBuffers.TryGetValue(request.UnitId, out var h)
                ? new List<HistoricalTransitionData>(h) : new();
            equipmentData = _equipmentBuffers.TryGetValue(request.UnitId, out var e)
                ? new List<MeasurementData>(e) : new();
        }

        if (request.HistoryData.Count > 0)
            historyData.AddRange(request.HistoryData);
        if (request.EquipmentStatus.Count > 0)
            equipmentData.AddRange(request.EquipmentStatus);

        var relevantHistory = historyData
            .Where(h => h.TransitionType == request.TransitionType.ToString())
            .OrderByDescending(h => h.TransitionTime)
            .Take(20)
            .ToList();

        var (ballValveHealth, guideVaneHealth) = AssessEquipmentHealth(
            request.UnitId, relevantHistory, equipmentData, settings);

        var optimalSequence = RunParticleSwarmOptimization(
            request.TransitionType, request.Head, target, relevantHistory, settings, cancellationToken);

        var feasibility = CheckCurveFeasibility(optimalSequence, ballValveHealth, guideVaneHealth, settings);

        var adjustedSequence = AdjustForEquipmentHealth(
            optimalSequence, ballValveHealth, guideVaneHealth, settings,
            out var wasAdjusted, out var adjustmentReason);

        var result = new SynergisticControlResult
        {
            UnitId = request.UnitId,
            OptimizationTime = DateTime.UtcNow,
            TransitionType = request.TransitionType,
            Head = request.Head,
            OptimalSequence = optimalSequence,
            FitnessScore = CalculateFitness(optimalSequence, target, settings),
            IterationsUsed = settings.MaxIterations,
            Converged = true,
            BallValveHealth = ballValveHealth,
            GuideVaneHealth = guideVaneHealth,
            Feasibility = feasibility.Feasibility,
            AdjustedSequence = adjustedSequence,
            WasAdjusted = wasAdjusted,
            DynamicPressureRise = adjustedSequence.PressureRise,
            DynamicSpeedRise = adjustedSequence.SpeedRise,
            DynamicTotalTime = adjustedSequence.TotalTime,
            AdjustmentReason = wasAdjusted ? adjustmentReason : string.Empty
        };

        return result;
    }

    private static SynergisticSequence RunParticleSwarmOptimization(
        TransitionType transitionType, double head, OptimizationTarget target,
        List<HistoricalTransitionData> history, SynergisticControlSettings settings,
        CancellationToken cancellationToken)
    {
        var rng = new Random(42);
        var populationSize = settings.PopulationSize;
        var particles = new (SynergisticSequence Position, SynergisticSequence Velocity, SynergisticSequence Best, double BestFitness)[populationSize];
        var globalBest = new SynergisticSequence();
        var globalBestFitness = double.MinValue;

        var (avgBallValve, avgGuideVane, avgPressure, avgSpeed) = CalculateHistoryAverages(history, settings);

        for (int i = 0; i < populationSize; i++)
        {
            var position = InitializeParticle(rng, avgBallValve, avgGuideVane, settings);
            var velocity = new SynergisticSequence();
            var fitness = CalculateFitness(position, target, settings);

            particles[i] = (position, velocity, position, fitness);

            if (fitness > globalBestFitness)
            {
                globalBestFitness = fitness;
                globalBest = CloneSequence(position);
            }
        }

        for (int iter = 0; iter < settings.MaxIterations && !cancellationToken.IsCancellationRequested; iter++)
        {
            for (int i = 0; i < populationSize; i++)
            {
                var (pos, vel, pBest, pBestFit) = particles[i];

                var r1 = rng.NextDouble();
                var r2 = rng.NextDouble();

                vel.BallValveDuration = settings.InertiaWeight * vel.BallValveDuration +
                    settings.CognitiveCoefficient * r1 * (pBest.BallValveDuration - pos.BallValveDuration) +
                    settings.SocialCoefficient * r2 * (globalBest.BallValveDuration - pos.BallValveDuration);
                vel.GuideVaneDuration = settings.InertiaWeight * vel.GuideVaneDuration +
                    settings.CognitiveCoefficient * r1 * (pBest.GuideVaneDuration - pos.GuideVaneDuration) +
                    settings.SocialCoefficient * r2 * (globalBest.GuideVaneDuration - pos.GuideVaneDuration);
                vel.GuideVaneStartDelay = settings.InertiaWeight * vel.GuideVaneStartDelay +
                    settings.CognitiveCoefficient * r1 * (pBest.GuideVaneStartDelay - pos.GuideVaneStartDelay) +
                    settings.SocialCoefficient * r2 * (globalBest.GuideVaneStartDelay - pos.GuideVaneStartDelay);

                pos.BallValveDuration = Math.Clamp(pos.BallValveDuration + vel.BallValveDuration,
                    settings.MinBallValveDuration, settings.MaxBallValveDuration);
                pos.GuideVaneDuration = Math.Clamp(pos.GuideVaneDuration + vel.GuideVaneDuration,
                    settings.MinGuideVaneDuration, settings.MaxGuideVaneDuration);
                pos.GuideVaneStartDelay = Math.Clamp(pos.GuideVaneStartDelay + vel.GuideVaneStartDelay, 0, 10);

                EstimateTransientEffects(pos, head, avgPressure, avgSpeed);

                var fitness = CalculateFitness(pos, target, settings);

                if (fitness > pBestFit)
                {
                    pBestFit = fitness;
                    pBest = CloneSequence(pos);
                }

                if (fitness > globalBestFitness)
                {
                    globalBestFitness = fitness;
                    globalBest = CloneSequence(pos);
                }

                particles[i] = (pos, vel, pBest, pBestFit);
            }
        }

        return globalBest;
    }

    private static (double AvgBallValve, double AvgGuideVane, double AvgPressure, double AvgSpeed) CalculateHistoryAverages(
        List<HistoricalTransitionData> history, SynergisticControlSettings settings)
    {
        if (history.Count == 0)
            return (15, 8, 8, 12);

        return (
            history.Average(h => h.BallValveDuration),
            history.Average(h => h.GuideVaneDuration),
            history.Average(h => h.PressureRise),
            history.Average(h => h.SpeedRise)
        );
    }

    private static SynergisticSequence InitializeParticle(
        Random rng, double avgBallValve, double avgGuideVane, SynergisticControlSettings settings)
    {
        return new SynergisticSequence
        {
            BallValveDuration = avgBallValve * (0.7 + rng.NextDouble() * 0.6),
            GuideVaneDuration = avgGuideVane * (0.7 + rng.NextDouble() * 0.6),
            BallValveStartDelay = 0,
            GuideVaneStartDelay = rng.NextDouble() * 5
        };
    }

    private static SynergisticSequence CloneSequence(SynergisticSequence seq)
    {
        return new SynergisticSequence
        {
            BallValveDuration = seq.BallValveDuration,
            GuideVaneDuration = seq.GuideVaneDuration,
            BallValveStartDelay = seq.BallValveStartDelay,
            GuideVaneStartDelay = seq.GuideVaneStartDelay,
            PressureRise = seq.PressureRise,
            SpeedRise = seq.SpeedRise,
            TotalTime = seq.TotalTime
        };
    }

    private static void EstimateTransientEffects(
        SynergisticSequence seq, double head, double basePressure, double baseSpeed)
    {
        var speedFactor = 15 / seq.BallValveDuration;
        var overlapFactor = Math.Max(0, 1 - seq.GuideVaneStartDelay / seq.BallValveDuration);

        seq.PressureRise = basePressure * speedFactor * (1 + overlapFactor * 0.3);
        seq.SpeedRise = baseSpeed * (seq.GuideVaneDuration / 8);
        seq.TotalTime = Math.Max(seq.BallValveDuration, seq.GuideVaneStartDelay + seq.GuideVaneDuration);
    }

    private static double CalculateFitness(SynergisticSequence seq, OptimizationTarget target, SynergisticControlSettings settings)
    {
        var pressureScore = seq.PressureRise <= settings.MaxAllowedPressureRise
            ? 1 - seq.PressureRise / settings.MaxAllowedPressureRise
            : -10;
        var speedScore = seq.SpeedRise <= settings.MaxAllowedSpeedRise
            ? 1 - seq.SpeedRise / settings.MaxAllowedSpeedRise
            : -10;
        var timeScore = 1 - seq.TotalTime / (settings.MaxBallValveDuration + settings.MaxGuideVaneDuration);

        return pressureScore * target.WeightPressure +
               speedScore * target.WeightSpeed +
               timeScore * target.WeightTime;
    }

    private static (EquipmentHealth BallValve, EquipmentHealth GuideVane) AssessEquipmentHealth(
        int unitId, List<HistoricalTransitionData> history, List<MeasurementData> equipmentData, SynergisticControlSettings settings)
    {
        var recentHistory = history.Take(5).ToList();

        var ballValveHealth = new EquipmentHealth
        {
            PointId = settings.BallValveDurationPointId,
            EquipmentName = "球阀",
            Status = EquipmentHealthStatus.Normal,
            HealthScore = 100,
            DelayRatio = 1.0
        };

        var guideVaneHealth = new EquipmentHealth
        {
            PointId = settings.GuideVaneDurationPointId,
            EquipmentName = "导叶",
            Status = EquipmentHealthStatus.Normal,
            HealthScore = 100,
            DelayRatio = 1.0
        };

        if (recentHistory.Count >= 3)
        {
            var avgBallValve = recentHistory.Average(h => h.BallValveDuration);
            var expectedBallValve = 15.0;
            ballValveHealth.DelayRatio = avgBallValve / expectedBallValve;
            ballValveHealth.HealthScore = Math.Max(0, 100 - (ballValveHealth.DelayRatio - 1) * 50);

            if (ballValveHealth.DelayRatio >= settings.JammedThreshold)
                ballValveHealth.Status = EquipmentHealthStatus.Jammed;
            else if (ballValveHealth.DelayRatio >= settings.SlowResponseThreshold)
                ballValveHealth.Status = EquipmentHealthStatus.SlowResponse;

            var avgGuideVane = recentHistory.Average(h => h.GuideVaneDuration);
            var expectedGuideVane = 8.0;
            guideVaneHealth.DelayRatio = avgGuideVane / expectedGuideVane;
            guideVaneHealth.HealthScore = Math.Max(0, 100 - (guideVaneHealth.DelayRatio - 1) * 50);

            if (guideVaneHealth.DelayRatio >= settings.JammedThreshold)
                guideVaneHealth.Status = EquipmentHealthStatus.Jammed;
            else if (guideVaneHealth.DelayRatio >= settings.SlowResponseThreshold)
                guideVaneHealth.Status = EquipmentHealthStatus.SlowResponse;
        }

        var bvPressure = equipmentData.FirstOrDefault(d => d.PointId == settings.BallValvePressurePointId)?.Value ?? 100;
        var gvPressure = equipmentData.FirstOrDefault(d => d.PointId == settings.GuideVanePressurePointId)?.Value ?? 100;

        if (bvPressure < 50) ballValveHealth.Status = EquipmentHealthStatus.Failed;
        if (gvPressure < 50) guideVaneHealth.Status = EquipmentHealthStatus.Failed;

        ballValveHealth.Diagnosis = BuildHealthDiagnosis(ballValveHealth);
        guideVaneHealth.Diagnosis = BuildHealthDiagnosis(guideVaneHealth);

        return (ballValveHealth, guideVaneHealth);
    }

    private static string BuildHealthDiagnosis(EquipmentHealth health)
    {
        return health.Status switch
        {
            EquipmentHealthStatus.Normal => $"设备正常，延迟比{health.DelayRatio:F2}",
            EquipmentHealthStatus.SlightlyDegraded => $"轻度退化，延迟比{health.DelayRatio:F2}",
            EquipmentHealthStatus.SlowResponse => $"响应迟缓，延迟比{health.DelayRatio:F2}，建议维护",
            EquipmentHealthStatus.Jammed => $"设备卡涩，延迟比{health.DelayRatio:F2}，需检修",
            EquipmentHealthStatus.Failed => "设备故障，无法操作",
            _ => "状态未知"
        };
    }

    private static FeasibilityCheckResult CheckCurveFeasibility(
        SynergisticSequence sequence, EquipmentHealth ballValveHealth, EquipmentHealth guideVaneHealth,
        SynergisticControlSettings settings)
    {
        var issues = new List<string>();
        var warnings = new List<string>();
        var score = 1.0;

        if (ballValveHealth.Status == EquipmentHealthStatus.Failed ||
            guideVaneHealth.Status == EquipmentHealthStatus.Failed)
        {
            issues.Add("关键设备故障");
            return new FeasibilityCheckResult
            {
                Feasibility = CurveFeasibility.NotExecutable,
                FeasibilityScore = 0,
                Issues = issues,
                Warnings = warnings
            };
        }

        if (ballValveHealth.Status == EquipmentHealthStatus.Jammed)
        {
            score *= 0.5;
            issues.Add("球阀卡涩");
        }
        if (guideVaneHealth.Status == EquipmentHealthStatus.Jammed)
        {
            score *= 0.5;
            issues.Add("导叶卡涩");
        }

        if (sequence.PressureRise > settings.MaxAllowedPressureRise * 0.9)
            warnings.Add("压力上升接近限值");
        if (sequence.SpeedRise > settings.MaxAllowedSpeedRise * 0.9)
            warnings.Add("转速上升接近限值");

        var feasibility = score >= settings.ExecutabilityThreshold
            ? CurveFeasibility.FullyExecutable
            : score >= 0.3
                ? CurveFeasibility.ConditionallyExecutable
                : CurveFeasibility.NotExecutable;

        if (issues.Count > 0 && feasibility == CurveFeasibility.FullyExecutable)
            feasibility = CurveFeasibility.RequiresAdjustment;

        return new FeasibilityCheckResult
        {
            Feasibility = feasibility,
            FeasibilityScore = score,
            Issues = issues,
            Warnings = warnings
        };
    }

    private static SynergisticSequence AdjustForEquipmentHealth(
        SynergisticSequence optimal, EquipmentHealth ballValveHealth, EquipmentHealth guideVaneHealth,
        SynergisticControlSettings settings, out bool wasAdjusted, out string reason)
    {
        wasAdjusted = false;
        reason = string.Empty;
        var adjusted = CloneSequence(optimal);
        var reasons = new List<string>();

        if (ballValveHealth.Status is EquipmentHealthStatus.Jammed or EquipmentHealthStatus.SlowResponse)
        {
            var factor = ballValveHealth.DelayRatio;
            adjusted.BallValveDuration *= factor;
            adjusted.GuideVaneStartDelay = Math.Max(adjusted.GuideVaneStartDelay, adjusted.BallValveDuration * 0.3);
            wasAdjusted = true;
            reasons.Add($"球阀动作时间延长{factor:F1}倍");
        }

        if (guideVaneHealth.Status is EquipmentHealthStatus.Jammed or EquipmentHealthStatus.SlowResponse)
        {
            var factor = guideVaneHealth.DelayRatio;
            adjusted.GuideVaneDuration *= factor;
            wasAdjusted = true;
            reasons.Add($"导叶动作时间延长{factor:F1}倍");
        }

        if (wasAdjusted)
        {
            EstimateTransientEffects(adjusted, 300, optimal.PressureRise, optimal.SpeedRise);
            reason = string.Join("；", reasons);
        }

        return adjusted;
    }
}
