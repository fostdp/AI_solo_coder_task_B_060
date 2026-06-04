using Dapper;
using MathNet.Numerics.Statistics;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;

namespace PumpedStorageMonitoring.Services;

public class SynergisticControlService
{
    private readonly DatabaseContext _dbContext;
    private readonly IOptions<SynergisticControlSettings> _settings;
    private readonly ILogger<SynergisticControlService> _logger;
    private readonly Dictionary<int, SynergisticControlResult> _lastResults = new();
    private readonly Dictionary<int, List<HistoricalTransitionData>> _historicalData = new();
    private readonly Dictionary<int, List<MeasurementData>> _equipmentStatusBuffers = new();
    private readonly object _lock = new();

    public SynergisticControlService(
        DatabaseContext dbContext,
        IOptions<SynergisticControlSettings> settings,
        ILogger<SynergisticControlService> logger)
    {
        _dbContext = dbContext;
        _settings = settings;
        _logger = logger;
    }

    public void AddEquipmentStatusData(int unitId, IEnumerable<MeasurementData> data)
    {
        var statusData = data.Where(d =>
            IsEquipmentStatusPoint(d.PointId) && d.UnitId == unitId).ToList();

        if (statusData.Count == 0) return;

        lock (_lock)
        {
            if (!_equipmentStatusBuffers.ContainsKey(unitId))
            {
                _equipmentStatusBuffers[unitId] = new List<MeasurementData>();
            }

            _equipmentStatusBuffers[unitId].AddRange(statusData);

            var maxAge = TimeSpan.FromHours(24);
            var cutoffTime = DateTime.UtcNow - maxAge;
            _equipmentStatusBuffers[unitId] = _equipmentStatusBuffers[unitId]
                .Where(d => d.Timestamp >= cutoffTime)
                .ToList();
        }
    }

    private static bool IsEquipmentStatusPoint(int pointId)
    {
        return pointId >= 55 && pointId <= 58;
    }

    public async Task<List<HistoricalTransitionData>> LoadHistoricalData(int unitId)
    {
        try
        {
            using var connection = _dbContext.CreateConnection();
            var data = await connection.QueryAsync<HistoricalTransitionData>(@"
                SELECT * FROM historical_transition_data
                WHERE unit_id = @UnitId
                ORDER BY transition_time DESC
                LIMIT 1000",
                new { UnitId = unitId });

            var result = data.ToList();

            lock (_lock)
            {
                _historicalData[unitId] = result;
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load historical transition data for unit {UnitId}", unitId);
            return new List<HistoricalTransitionData>();
        }
    }

    public async Task<SynergisticControlResult> OptimizeSynergisticControl(int unitId,
        UnitOperatingCondition fromCondition, UnitOperatingCondition toCondition)
    {
        var settings = _settings.Value;

        var historicalData = await LoadHistoricalData(unitId);
        var relevantHistory = historicalData
            .Where(d => d.FromCondition == fromCondition && d.ToCondition == toCondition)
            .Where(d => d.MeetsGuarantee)
            .ToList();

        if (relevantHistory.Count < 3)
        {
            var defaultResult = GenerateDefaultResult(unitId, fromCondition, toCondition, settings);
            lock (_lock)
            {
                _lastResults[unitId] = defaultResult;
            }
            return defaultResult;
        }

        var optimizer = settings.Algorithm == OptimizationAlgorithm.PSO
            ? (IOptimizer)new PsoOptimizer(settings)
            : new GeneticAlgorithmOptimizer(settings);

        var baselineParams = new OptimizationParams
        {
            BallValveStartDelay = relevantHistory.Select(d => d.BallValveStartTime).Average(),
            GuideVaneStartDelay = relevantHistory.Select(d => d.GuideVaneStartTime).Average()
        };

        var optimizationResult = optimizer.Optimize(baselineParams, relevantHistory,
            (param, history) => CalculateFitness(param, history, settings));

        var estimatedMetrics = EstimateTransitionMetrics(optimizationResult, relevantHistory);

        var recommendedSequence = GenerateRecommendedSequence(
            optimizationResult, estimatedMetrics, settings);

        var result = new SynergisticControlResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            FromCondition = fromCondition,
            ToCondition = toCondition,
            OptimalBallValveStartDelay = optimizationResult.BallValveStartDelay,
            OptimalGuideVaneStartDelay = optimizationResult.GuideVaneStartDelay,
            OptimalOverlapTime = optimizationResult.GuideVaneStartDelay + settings.GuideVaneOptimalDuration
                - (optimizationResult.BallValveStartDelay + settings.BallValveOptimalDuration),
            EstimatedPressureRise = estimatedMetrics.PressureRise,
            EstimatedSpeedRise = estimatedMetrics.SpeedRise,
            EstimatedTotalTime = estimatedMetrics.TotalTime,
            FitnessScore = optimizationResult.Fitness,
            RecommendedSequence = recommendedSequence,
            OptimizationConvergence = optimizationResult.ConvergenceHistory,
            Notes = $"基于{relevantHistory.Count}条历史数据优化，" +
                    $"算法：{settings.Algorithm}，" +
                    $"迭代次数：{optimizationResult.ConvergenceHistory.Count}"
        };

        var bvHealth = AssessEquipmentHealth(unitId, settings.BallValveStatusPointId,
            "球阀", settings.BallValveOptimalDuration, relevantHistory, settings);
        var gvHealth = AssessEquipmentHealth(unitId, settings.GuideVaneStatusPointId,
            "导叶", settings.GuideVaneOptimalDuration, relevantHistory, settings);

        result.BallValveHealth = bvHealth;
        result.GuideVaneHealth = gvHealth;

        var feasibility = CheckCurveFeasibility(optimizationResult, bvHealth, gvHealth, settings);
        result.Feasibility = feasibility;

        if (feasibility.RequiresAdjustment && feasibility.Feasibility != CurveFeasibility.NotExecutable)
        {
            var (adjustedParams, adjustedSequence, adjustedMetrics) =
                AdjustOptimizationForEquipmentHealth(optimizationResult, bvHealth, gvHealth,
                    recommendedSequence, settings, relevantHistory);

            result.AdjustedSequence = adjustedSequence;
            result.WasAdjusted = true;
            result.DynamicPressureRise = adjustedMetrics.PressureRise;
            result.DynamicSpeedRise = adjustedMetrics.SpeedRise;
            result.DynamicTotalTime = adjustedMetrics.TotalTime;
            result.AdjustmentReason = BuildAdjustmentReason(bvHealth, gvHealth);
            result.OptimalBallValveStartDelay = adjustedParams.BallValveStartDelay;
            result.OptimalGuideVaneStartDelay = adjustedParams.GuideVaneStartDelay;
        }
        else if (feasibility.Feasibility == CurveFeasibility.NotExecutable)
        {
            result.WasAdjusted = false;
            result.AdjustmentReason = BuildNotExecutableReason(bvHealth, gvHealth);
        }

        lock (_lock)
        {
            _lastResults[unitId] = result;
        }

        await SaveResult(result);

        return result;
    }

    private static SynergisticControlResult GenerateDefaultResult(int unitId,
        UnitOperatingCondition fromCondition, UnitOperatingCondition toCondition,
        SynergisticControlSettings settings)
    {
        var defaultDelay = CalculateDefaultDelays(fromCondition, toCondition);

        return new SynergisticControlResult
        {
            UnitId = unitId,
            AnalysisTime = DateTime.UtcNow,
            FromCondition = fromCondition,
            ToCondition = toCondition,
            OptimalBallValveStartDelay = defaultDelay.BallValve,
            OptimalGuideVaneStartDelay = defaultDelay.GuideVane,
            OptimalOverlapTime = defaultDelay.GuideVane + settings.GuideVaneOptimalDuration
                - (defaultDelay.BallValve + settings.BallValveOptimalDuration),
            EstimatedPressureRise = 0.25,
            EstimatedSpeedRise = 0.30,
            EstimatedTotalTime = 25.0,
            FitnessScore = 0.75,
            RecommendedSequence = GenerateDefaultSequence(defaultDelay, settings),
            OptimizationConvergence = new List<double> { 0.75 },
            Notes = "历史数据不足，使用默认时序参数"
        };
    }

    private static (double BallValve, double GuideVane) CalculateDefaultDelays(
        UnitOperatingCondition fromCondition, UnitOperatingCondition toCondition)
    {
        return (fromCondition, toCondition) switch
        {
            (UnitOperatingCondition.Shutdown, UnitOperatingCondition.Generating) => (0.0, 2.0),
            (UnitOperatingCondition.Generating, UnitOperatingCondition.Shutdown) => (1.0, 0.0),
            (UnitOperatingCondition.Shutdown, UnitOperatingCondition.Pumping) => (0.0, 3.0),
            (UnitOperatingCondition.Pumping, UnitOperatingCondition.Shutdown) => (0.5, 0.0),
            (UnitOperatingCondition.Generating, UnitOperatingCondition.Pumping) => (2.0, 5.0),
            (UnitOperatingCondition.Pumping, UnitOperatingCondition.Generating) => (3.0, 6.0),
            _ => (0.0, 2.0)
        };
    }

    private static double CalculateFitness(OptimizationParams param,
        List<HistoricalTransitionData> history, SynergisticControlSettings settings)
    {
        var similarCases = history
            .Select(h => new
            {
                Distance = Math.Abs(h.BallValveStartTime - param.BallValveStartDelay) +
                          Math.Abs(h.GuideVaneStartTime - param.GuideVaneStartDelay),
                h.ObservedPressureRise,
                h.ObservedSpeedRise,
                h.ObservedTransitionTime
            })
            .OrderBy(h => h.Distance)
            .Take(5)
            .ToList();

        if (similarCases.Count == 0) return 0.0;

        var avgPressureRise = similarCases.Average(c => c.ObservedPressureRise);
        var avgSpeedRise = similarCases.Average(c => c.ObservedSpeedRise);
        var avgTotalTime = similarCases.Average(c => c.ObservedTransitionTime);

        var pressureScore = Math.Max(0, 1 - avgPressureRise / 0.3);
        var speedScore = Math.Max(0, 1 - avgSpeedRise / 0.4);
        var timeScore = Math.Max(0, 1 - avgTotalTime / 30.0);

        var fitness = settings.WeightPressureRise * pressureScore +
                     settings.WeightSpeedRise * speedScore +
                     settings.WeightTransitionTime * timeScore;

        return fitness;
    }

    private static (double PressureRise, double SpeedRise, double TotalTime) EstimateTransitionMetrics(
        OptimizationParams param, List<HistoricalTransitionData> history)
    {
        var similarCases = history
            .Select(h => new
            {
                Distance = Math.Abs(h.BallValveStartTime - param.BallValveStartDelay) +
                          Math.Abs(h.GuideVaneStartTime - param.GuideVaneStartDelay),
                h.ObservedPressureRise,
                h.ObservedSpeedRise,
                h.ObservedTransitionTime
            })
            .OrderBy(h => h.Distance)
            .Take(3)
            .ToList();

        if (similarCases.Count == 0)
        {
            return (0.25, 0.30, 25.0);
        }

        var weights = similarCases.Select(c => 1.0 / (c.Distance + 0.1)).ToList();
        var totalWeight = weights.Sum();

        var pressureRise = similarCases.Zip(weights, (c, w) => c.ObservedPressureRise * w).Sum() / totalWeight;
        var speedRise = similarCases.Zip(weights, (c, w) => c.ObservedSpeedRise * w).Sum() / totalWeight;
        var totalTime = similarCases.Zip(weights, (c, w) => c.ObservedTransitionTime * w).Sum() / totalWeight;

        return (pressureRise, speedRise, totalTime);
    }

    private static List<ValveActionSequence> GenerateRecommendedSequence(
        OptimizationParams param, (double PressureRise, double SpeedRise, double TotalTime) metrics,
        SynergisticControlSettings settings)
    {
        var sequence = new List<ValveActionSequence>
        {
            new()
            {
                Name = "球阀开启前检查",
                StartTime = 0.0,
                Duration = param.BallValveStartDelay,
                Description = "检查球阀压力、油压、电源状态",
                IsCritical = true
            },
            new()
            {
                Name = "球阀开启",
                StartTime = param.BallValveStartDelay,
                Duration = settings.BallValveOptimalDuration,
                Description = "球阀从全关到全开",
                IsCritical = true
            },
            new()
            {
                Name = "导叶开启前准备",
                StartTime = 0.0,
                Duration = param.GuideVaneStartDelay,
                Description = "调速器建压、转速跟踪",
                IsCritical = false
            },
            new()
            {
                Name = "导叶开启",
                StartTime = param.GuideVaneStartDelay,
                Duration = settings.GuideVaneOptimalDuration,
                Description = "导叶按最优速率开启",
                IsCritical = true
            },
            new()
            {
                Name = "并网带负荷",
                StartTime = param.GuideVaneStartDelay + settings.GuideVaneOptimalDuration,
                Duration = 5.0,
                Description = "断路器合闸、带初始负荷",
                IsCritical = true
            },
            new()
            {
                Name = "负荷提升",
                StartTime = param.GuideVaneStartDelay + settings.GuideVaneOptimalDuration + 5.0,
                Duration = 10.0,
                Description = "按速率限制提升至目标负荷",
                IsCritical = false
            }
        };

        return sequence;
    }

    private static List<ValveActionSequence> GenerateDefaultSequence(
        (double BallValve, double GuideVane) delays, SynergisticControlSettings settings)
    {
        return GenerateRecommendedSequence(
            new OptimizationParams
            {
                BallValveStartDelay = delays.BallValve,
                GuideVaneStartDelay = delays.GuideVane
            },
            (0.25, 0.30, 25.0),
            settings);
    }

    private async Task SaveResult(SynergisticControlResult result)
    {
        try
        {
            using var connection = _dbContext.CreateConnection();
            await connection.ExecuteAsync(@"
                INSERT INTO synergistic_control_results (
                    unit_id, analysis_time, from_condition, to_condition,
                    optimal_ball_valve_start_delay, optimal_guide_vane_start_delay,
                    optimal_overlap_time, estimated_pressure_rise, estimated_speed_rise,
                    estimated_total_time, fitness_score, notes
                ) VALUES (
                    @UnitId, @AnalysisTime, @FromCondition, @ToCondition,
                    @OptimalBallValveStartDelay, @OptimalGuideVaneStartDelay,
                    @OptimalOverlapTime, @EstimatedPressureRise, @EstimatedSpeedRise,
                    @EstimatedTotalTime, @FitnessScore, @Notes
                )", result);

            Telemetry.SynergisticOptimizations.Add(1);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save synergistic control result for unit {UnitId}", result.UnitId);
        }
    }

    public SynergisticControlResult? GetLastResult(int unitId)
    {
        lock (_lock)
        {
            return _lastResults.TryGetValue(unitId, out var result) ? result : null;
        }
    }

    public List<GanttTask> GenerateGanttChart(int unitId)
    {
        var result = GetLastResult(unitId);
        if (result == null) return new List<GanttTask>();

        var ganttTasks = new List<GanttTask>();
        var colors = new Dictionary<string, string>
        {
            ["球阀开启前检查"] = "#2196F3",
            ["球阀开启"] = "#4CAF50",
            ["导叶开启前准备"] = "#9C27B0",
            ["导叶开启"] = "#FF9800",
            ["并网带负荷"] = "#F44336",
            ["负荷提升"] = "#00BCD4"
        };

        foreach (var seq in result.RecommendedSequence)
        {
            ganttTasks.Add(new GanttTask
            {
                TaskName = seq.Name,
                Start = seq.StartTime,
                Duration = seq.Duration,
                Color = colors.TryGetValue(seq.Name, out var color) ? color : "#888888",
                Status = seq.IsCritical ? "关键路径" : "非关键"
            });
        }

        return ganttTasks;
    }

    public async Task RecordHistoricalTransition(HistoricalTransitionData data)
    {
        try
        {
            using var connection = _dbContext.CreateConnection();
            await connection.ExecuteAsync(@"
                INSERT INTO historical_transition_data (
                    unit_id, transition_time, from_condition, to_condition,
                    ball_valve_start_time, ball_valve_duration,
                    guide_vane_start_time, guide_vane_duration,
                    observed_pressure_rise, observed_speed_rise,
                    observed_transition_time, meets_guarantee
                ) VALUES (
                    @UnitId, @TransitionTime, @FromCondition, @ToCondition,
                    @BallValveStartTime, @BallValveDuration,
                    @GuideVaneStartTime, @GuideVaneDuration,
                    @ObservedPressureRise, @ObservedSpeedRise,
                    @ObservedTransitionTime, @MeetsGuarantee
                )", data);

            lock (_lock)
            {
                if (!_historicalData.ContainsKey(data.UnitId))
                {
                    _historicalData[data.UnitId] = new List<HistoricalTransitionData>();
                }
                _historicalData[data.UnitId].Insert(0, data);
                if (_historicalData[data.UnitId].Count > 1000)
                {
                    _historicalData[data.UnitId] = _historicalData[data.UnitId].Take(1000).ToList();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record historical transition for unit {UnitId}", data.UnitId);
        }
    }

    private EquipmentHealth AssessEquipmentHealth(int unitId, int pointId, string equipmentName,
        double expectedDuration, List<HistoricalTransitionData> relevantHistory,
        SynergisticControlSettings settings)
    {
        List<MeasurementData>? statusData;
        lock (_lock)
        {
            _equipmentStatusBuffers.TryGetValue(unitId, out statusData);
        }

        var health = new EquipmentHealth
        {
            PointId = pointId,
            EquipmentName = equipmentName,
            Status = EquipmentHealthStatus.Normal,
            HealthScore = 1.0,
            ExpectedDuration = expectedDuration,
            LastActionTime = DateTime.UtcNow
        };

        var actualDuration = expectedDuration;

        if (relevantHistory.Count >= 5)
        {
            var recentHistory = relevantHistory
                .OrderByDescending(h => h.TransitionTime)
                .Take(5)
                .ToList();

            var avgDuration = equipmentName == "球阀"
                ? recentHistory.Average(h => h.BallValveDuration)
                : recentHistory.Average(h => h.GuideVaneDuration);

            actualDuration = avgDuration;
            health.ActualDuration = avgDuration;
            health.DelayRatio = avgDuration / expectedDuration;

            if (health.DelayRatio >= settings.JammedThreshold)
            {
                health.Status = EquipmentHealthStatus.Jammed;
                health.HealthScore = 0.3;
                health.Diagnosis = "设备卡涩严重，动作时间超过正常2倍，建议紧急检修";
            }
            else if (health.DelayRatio >= settings.SlowResponseThreshold)
            {
                health.Status = EquipmentHealthStatus.SlowResponse;
                health.HealthScore = 0.6;
                health.Diagnosis = "设备响应迟缓，动作时间比正常值增加30%以上";
            }
            else if (health.DelayRatio >= 1.1)
            {
                health.Status = EquipmentHealthStatus.SlightlyDegraded;
                health.HealthScore = 0.85;
                health.Diagnosis = "设备性能轻度退化，建议定期检查";
            }
            else
            {
                health.Status = EquipmentHealthStatus.Normal;
                health.HealthScore = 1.0;
                health.Diagnosis = "设备运行正常";
            }
        }

        if (statusData != null && statusData.Count > 0)
        {
            var latestStatus = statusData
                .Where(d => d.PointId == pointId)
                .OrderByDescending(d => d.Timestamp)
                .FirstOrDefault();

            if (latestStatus != null)
            {
                health.LastActionTime = latestStatus.Timestamp;
                if (latestStatus.Status == PointStatus.Alarm)
                {
                    health.Status = EquipmentHealthStatus.Failed;
                    health.HealthScore = 0;
                    health.Diagnosis = "设备反馈故障信号，禁止操作";
                }
                else if (latestStatus.Status == PointStatus.Warning)
                {
                    health.Status = EquipmentHealthStatus.SlowResponse;
                    health.HealthScore = Math.Min(health.HealthScore, 0.5);
                    health.Diagnosis += "（设备存在预警信号）";
                }
            }
        }

        return health;
    }

    private static FeasibilityCheckResult CheckCurveFeasibility(
        OptimizationResult optimizedParams, EquipmentHealth bvHealth, EquipmentHealth gvHealth,
        SynergisticControlSettings settings)
    {
        var result = new FeasibilityCheckResult
        {
            Feasibility = CurveFeasibility.FullyExecutable,
            ExecutabilityScore = 1.0
        };

        if (bvHealth.Status == EquipmentHealthStatus.Failed ||
            gvHealth.Status == EquipmentHealthStatus.Failed)
        {
            result.Feasibility = CurveFeasibility.NotExecutable;
            result.ExecutabilityScore = 0;
            result.Issues.Add("核心设备故障，工况切换不可执行");
            if (bvHealth.Status == EquipmentHealthStatus.Failed)
                result.Issues.Add("球阀反馈故障");
            if (gvHealth.Status == EquipmentHealthStatus.Failed)
                result.Issues.Add("导叶反馈故障");
            return result;
        }

        if (bvHealth.Status == EquipmentHealthStatus.Jammed ||
            gvHealth.Status == EquipmentHealthStatus.Jammed)
        {
            result.Feasibility = CurveFeasibility.ConditionallyExecutable;
            result.ExecutabilityScore = 0.3;
            result.RequiresAdjustment = true;
            result.Issues.Add("设备卡涩，需动态调整时序曲线");
            if (bvHealth.Status == EquipmentHealthStatus.Jammed)
                result.Warnings.Add("球阀卡涩，动作时间大幅延长");
            if (gvHealth.Status == EquipmentHealthStatus.Jammed)
                result.Warnings.Add("导叶卡涩，动作时间大幅延长");
            return result;
        }

        if (bvHealth.Status == EquipmentHealthStatus.SlowResponse ||
            gvHealth.Status == EquipmentHealthStatus.SlowResponse)
        {
            result.Feasibility = CurveFeasibility.RequiresAdjustment;
            result.ExecutabilityScore = 0.6;
            result.RequiresAdjustment = true;
            result.Warnings.Add("设备响应迟缓，已自动调整优化参数");
        }

        if (bvHealth.Status == EquipmentHealthStatus.SlightlyDegraded ||
            gvHealth.Status == EquipmentHealthStatus.SlightlyDegraded)
        {
            result.Feasibility = CurveFeasibility.RequiresAdjustment;
            result.ExecutabilityScore = 0.8;
            result.RequiresAdjustment = true;
            result.Warnings.Add("设备轻度退化，优化参数已做微调");
        }

        if (bvHealth.DelayRatio > settings.MaxAllowableDurationRatio ||
            gvHealth.DelayRatio > settings.MaxAllowableDurationRatio)
        {
            result.Feasibility = CurveFeasibility.NotExecutable;
            result.ExecutabilityScore = 0.2;
            result.Issues.Add("设备实际动作时间超过允许最大值的3倍，不建议执行切换");
        }

        result.ExecutabilityScore = Math.Min(
            bvHealth.HealthScore * 0.5 + gvHealth.HealthScore * 0.5,
            result.ExecutabilityScore);

        if (result.ExecutabilityScore < settings.ExecutabilityThreshold)
        {
            result.RequiresAdjustment = true;
            if (result.ExecutabilityScore < 0.3)
                result.Feasibility = CurveFeasibility.NotExecutable;
        }

        return result;
    }

    private static (OptimizationResult AdjustedParams, List<ValveActionSequence> AdjustedSequence,
        (double PressureRise, double SpeedRise, double TotalTime) AdjustedMetrics)
        AdjustOptimizationForEquipmentHealth(OptimizationResult originalParams,
        EquipmentHealth bvHealth, EquipmentHealth gvHealth,
        List<ValveActionSequence> originalSequence, SynergisticControlSettings settings,
        List<HistoricalTransitionData> history)
    {
        var adjustedBvDelay = originalParams.BallValveStartDelay;
        var adjustedGvDelay = originalParams.GuideVaneStartDelay;
        var adjustedBvDuration = settings.BallValveOptimalDuration * bvHealth.DelayRatio;
        var adjustedGvDuration = settings.GuideVaneOptimalDuration * gvHealth.DelayRatio;

        if (bvHealth.Status == EquipmentHealthStatus.Jammed)
        {
            adjustedBvDelay -= 1.0;
            adjustedGvDelay = adjustedBvDelay + adjustedBvDuration * 0.5;
        }
        else if (bvHealth.Status == EquipmentHealthStatus.SlowResponse)
        {
            adjustedBvDelay -= 0.5;
            adjustedGvDelay = adjustedBvDelay + adjustedBvDuration * 0.3;
        }

        if (gvHealth.Status == EquipmentHealthStatus.Jammed)
        {
            adjustedGvDelay += 1.0;
        }
        else if (gvHealth.Status == EquipmentHealthStatus.SlowResponse)
        {
            adjustedGvDelay += 0.5;
        }

        adjustedBvDelay = Math.Clamp(adjustedBvDelay, settings.MinOverlapTime, settings.MaxOverlapTime + 10);
        adjustedGvDelay = Math.Clamp(adjustedGvDelay, settings.MinOverlapTime, settings.MaxOverlapTime + 15);

        var adjustedSequence = new List<ValveActionSequence>();
        foreach (var task in originalSequence)
        {
            var newTask = new ValveActionSequence
            {
                Name = task.Name,
                StartTime = task.StartTime,
                Duration = task.Duration,
                Description = task.Description,
                IsCritical = task.IsCritical
            };

            if (task.Name == "球阀开启前检查")
            {
                newTask.Duration = Math.Max(adjustedBvDelay, 1.0);
                newTask.StartTime = 0;
            }
            else if (task.Name == "球阀开启")
            {
                newTask.StartTime = adjustedBvDelay;
                newTask.Duration = adjustedBvDuration;
            }
            else if (task.Name == "导叶开启前准备")
            {
                newTask.Duration = Math.Max(adjustedGvDelay, 1.0);
            }
            else if (task.Name == "导叶开启")
            {
                newTask.StartTime = adjustedGvDelay;
                newTask.Duration = adjustedGvDuration;
            }
            else if (task.Name == "并网带负荷")
            {
                newTask.StartTime = adjustedGvDelay + adjustedGvDuration;
            }
            else if (task.Name == "负荷提升")
            {
                newTask.StartTime = adjustedGvDelay + adjustedGvDuration + 5.0;
            }

            adjustedSequence.Add(newTask);
        }

        var originalMetrics = EstimateTransitionMetrics(
            new OptimizationParams
            {
                BallValveStartDelay = adjustedBvDelay,
                GuideVaneStartDelay = adjustedGvDelay
            }, history);

        var penaltyFactor = Math.Max(bvHealth.DelayRatio, gvHealth.DelayRatio);
        var adjustedMetrics = (
            PressureRise: Math.Min(originalMetrics.PressureRise * penaltyFactor, 0.5),
            SpeedRise: Math.Min(originalMetrics.SpeedRise * penaltyFactor, 0.6),
            TotalTime: adjustedSequence.Max(t => t.StartTime + t.Duration)
        );

        var adjustedResult = new OptimizationResult
        {
            BallValveStartDelay = adjustedBvDelay,
            GuideVaneStartDelay = adjustedGvDelay,
            Fitness = originalParams.Fitness * (bvHealth.HealthScore * 0.5 + gvHealth.HealthScore * 0.5),
            ConvergenceHistory = originalParams.ConvergenceHistory
        };

        return (adjustedResult, adjustedSequence, adjustedMetrics);
    }

    private static string BuildAdjustmentReason(EquipmentHealth bvHealth, EquipmentHealth gvHealth)
    {
        var reasons = new List<string>();
        if (bvHealth.Status != EquipmentHealthStatus.Normal)
            reasons.Add($"球阀状态：{bvHealth.Status}（{bvHealth.Diagnosis}）");
        if (gvHealth.Status != EquipmentHealthStatus.Normal)
            reasons.Add($"导叶状态：{gvHealth.Status}（{gvHealth.Diagnosis}）");
        return string.Join("；", reasons);
    }

    private static string BuildNotExecutableReason(EquipmentHealth bvHealth, EquipmentHealth gvHealth)
    {
        var reasons = new List<string>();
        if (bvHealth.Status == EquipmentHealthStatus.Failed)
            reasons.Add("球阀故障");
        if (gvHealth.Status == EquipmentHealthStatus.Failed)
            reasons.Add("导叶故障");
        if (bvHealth.Status == EquipmentHealthStatus.Jammed)
            reasons.Add("球阀严重卡涩");
        if (gvHealth.Status == EquipmentHealthStatus.Jammed)
            reasons.Add("导叶严重卡涩");
        if (bvHealth.DelayRatio > 3.0 || gvHealth.DelayRatio > 3.0)
            reasons.Add("设备动作时间超过允许极限");

        return "工况切换不可执行：" + string.Join("，", reasons) + "。请先检修设备。";
    }
}

public interface IOptimizer
{
    OptimizationResult Optimize(OptimizationParams baseline,
        List<HistoricalTransitionData> history,
        Func<OptimizationParams, List<HistoricalTransitionData>, double> fitnessFunc);
}

public class OptimizationParams
{
    public double BallValveStartDelay { get; set; }
    public double GuideVaneStartDelay { get; set; }
    public double Fitness { get; set; }
}

public class OptimizationResult : OptimizationParams
{
    public List<double> ConvergenceHistory { get; set; } = new();
}

public class PsoOptimizer : IOptimizer
{
    private readonly SynergisticControlSettings _settings;

    public PsoOptimizer(SynergisticControlSettings settings)
    {
        _settings = settings;
    }

    public OptimizationResult Optimize(OptimizationParams baseline,
        List<HistoricalTransitionData> history,
        Func<OptimizationParams, List<HistoricalTransitionData>, double> fitnessFunc)
    {
        var particleCount = _settings.PsoParticleCount;
        var maxIterations = _settings.PsoMaxIterations;
        var w = _settings.PsoInertiaWeight;
        var c1 = _settings.PsoCognitiveCoeff;
        var c2 = _settings.PsoSocialCoeff;

        var particles = new Particle[particleCount];
        var velocities = new (double BV, double GV)[particleCount];
        var personalBests = new Particle[particleCount];
        var globalBest = new Particle { Fitness = 0 };

        var random = new Random();
        for (int i = 0; i < particleCount; i++)
        {
            particles[i] = new Particle
            {
                BallValveStartDelay = baseline.BallValveStartDelay + (random.NextDouble() - 0.5) * 4.0,
                GuideVaneStartDelay = baseline.GuideVaneStartDelay + (random.NextDouble() - 0.5) * 4.0
            };

            particles[i].BallValveStartDelay = Math.Clamp(particles[i].BallValveStartDelay,
                _settings.MinOverlapTime, _settings.MaxOverlapTime + 5);
            particles[i].GuideVaneStartDelay = Math.Clamp(particles[i].GuideVaneStartDelay,
                _settings.MinOverlapTime, _settings.MaxOverlapTime + 8);

            particles[i].Fitness = fitnessFunc(particles[i], history);
            personalBests[i] = (Particle)particles[i].Clone();

            if (particles[i].Fitness > globalBest.Fitness)
            {
                globalBest = (Particle)particles[i].Clone();
            }

            velocities[i] = (random.NextDouble() * 0.5, random.NextDouble() * 0.5);
        }

        var convergence = new List<double>();

        for (int iter = 0; iter < maxIterations; iter++)
        {
            for (int i = 0; i < particleCount; i++)
            {
                var r1 = random.NextDouble();
                var r2 = random.NextDouble();

                velocities[i].BV = w * velocities[i].BV +
                    c1 * r1 * (personalBests[i].BallValveStartDelay - particles[i].BallValveStartDelay) +
                    c2 * r2 * (globalBest.BallValveStartDelay - particles[i].BallValveStartDelay);

                velocities[i].GV = w * velocities[i].GV +
                    c1 * r1 * (personalBests[i].GuideVaneStartDelay - particles[i].GuideVaneStartDelay) +
                    c2 * r2 * (globalBest.GuideVaneStartDelay - particles[i].GuideVaneStartDelay);

                velocities[i].BV = Math.Clamp(velocities[i].BV, -1.0, 1.0);
                velocities[i].GV = Math.Clamp(velocities[i].GV, -1.0, 1.0);

                particles[i].BallValveStartDelay += velocities[i].BV;
                particles[i].GuideVaneStartDelay += velocities[i].GV;

                particles[i].BallValveStartDelay = Math.Clamp(particles[i].BallValveStartDelay,
                    _settings.MinOverlapTime, _settings.MaxOverlapTime + 5);
                particles[i].GuideVaneStartDelay = Math.Clamp(particles[i].GuideVaneStartDelay,
                    _settings.MinOverlapTime, _settings.MaxOverlapTime + 8);

                particles[i].Fitness = fitnessFunc(particles[i], history);

                if (particles[i].Fitness > personalBests[i].Fitness)
                {
                    personalBests[i] = (Particle)particles[i].Clone();
                }

                if (particles[i].Fitness > globalBest.Fitness)
                {
                    globalBest = (Particle)particles[i].Clone();
                }
            }

            convergence.Add(globalBest.Fitness);

            if (iter > 20 && Math.Abs(convergence[iter] - convergence[iter - 20]) < 0.001)
            {
                break;
            }
        }

        return new OptimizationResult
        {
            BallValveStartDelay = globalBest.BallValveStartDelay,
            GuideVaneStartDelay = globalBest.GuideVaneStartDelay,
            Fitness = globalBest.Fitness,
            ConvergenceHistory = convergence
        };
    }
}

public class Particle : OptimizationParams, ICloneable
{
    public object Clone()
    {
        return new Particle
        {
            BallValveStartDelay = this.BallValveStartDelay,
            GuideVaneStartDelay = this.GuideVaneStartDelay,
            Fitness = this.Fitness
        };
    }
}

public class GeneticAlgorithmOptimizer : IOptimizer
{
    private readonly SynergisticControlSettings _settings;

    public GeneticAlgorithmOptimizer(SynergisticControlSettings settings)
    {
        _settings = settings;
    }

    public OptimizationResult Optimize(OptimizationParams baseline,
        List<HistoricalTransitionData> history,
        Func<OptimizationParams, List<HistoricalTransitionData>, double> fitnessFunc)
    {
        var populationSize = _settings.GaPopulationSize;
        var maxGenerations = _settings.GaMaxGenerations;
        var crossoverRate = _settings.GaCrossoverRate;
        var mutationRate = _settings.GaMutationRate;

        var random = new Random();
        var population = new List<OptimizationParams>();

        for (int i = 0; i < populationSize; i++)
        {
            var individual = new OptimizationParams
            {
                BallValveStartDelay = baseline.BallValveStartDelay + (random.NextDouble() - 0.5) * 4.0,
                GuideVaneStartDelay = baseline.GuideVaneStartDelay + (random.NextDouble() - 0.5) * 4.0
            };

            individual.BallValveStartDelay = Math.Clamp(individual.BallValveStartDelay,
                _settings.MinOverlapTime, _settings.MaxOverlapTime + 5);
            individual.GuideVaneStartDelay = Math.Clamp(individual.GuideVaneStartDelay,
                _settings.MinOverlapTime, _settings.MaxOverlapTime + 8);

            individual.Fitness = fitnessFunc(individual, history);
            population.Add(individual);
        }

        var convergence = new List<double>();
        OptimizationParams? overallBest = null;

        for (int gen = 0; gen < maxGenerations; gen++)
        {
            var sortedPopulation = population.OrderByDescending(p => p.Fitness).ToList();
            var bestInGen = sortedPopulation.First();

            if (overallBest == null || bestInGen.Fitness > overallBest.Fitness)
            {
                overallBest = new OptimizationParams
                {
                    BallValveStartDelay = bestInGen.BallValveStartDelay,
                    GuideVaneStartDelay = bestInGen.GuideVaneStartDelay,
                    Fitness = bestInGen.Fitness
                };
            }

            convergence.Add(overallBest.Fitness);

            if (gen > 20 && Math.Abs(convergence[gen] - convergence[gen - 20]) < 0.001)
            {
                break;
            }

            var newPopulation = new List<OptimizationParams>();

            newPopulation.Add(sortedPopulation[0]);
            newPopulation.Add(sortedPopulation[1]);

            while (newPopulation.Count < populationSize)
            {
                var parent1 = TournamentSelection(sortedPopulation, random);
                var parent2 = TournamentSelection(sortedPopulation, random);

                OptimizationParams child1, child2;

                if (random.NextDouble() < crossoverRate)
                {
                    (child1, child2) = Crossover(parent1, parent2, random);
                }
                else
                {
                    child1 = new OptimizationParams
                    {
                        BallValveStartDelay = parent1.BallValveStartDelay,
                        GuideVaneStartDelay = parent1.GuideVaneStartDelay
                    };
                    child2 = new OptimizationParams
                    {
                        BallValveStartDelay = parent2.BallValveStartDelay,
                        GuideVaneStartDelay = parent2.GuideVaneStartDelay
                    };
                }

                if (random.NextDouble() < mutationRate)
                {
                    Mutate(child1, random);
                }
                if (random.NextDouble() < mutationRate)
                {
                    Mutate(child2, random);
                }

                child1.BallValveStartDelay = Math.Clamp(child1.BallValveStartDelay,
                    _settings.MinOverlapTime, _settings.MaxOverlapTime + 5);
                child1.GuideVaneStartDelay = Math.Clamp(child1.GuideVaneStartDelay,
                    _settings.MinOverlapTime, _settings.MaxOverlapTime + 8);
                child2.BallValveStartDelay = Math.Clamp(child2.BallValveStartDelay,
                    _settings.MinOverlapTime, _settings.MaxOverlapTime + 5);
                child2.GuideVaneStartDelay = Math.Clamp(child2.GuideVaneStartDelay,
                    _settings.MinOverlapTime, _settings.MaxOverlapTime + 8);

                child1.Fitness = fitnessFunc(child1, history);
                child2.Fitness = fitnessFunc(child2, history);

                newPopulation.Add(child1);
                if (newPopulation.Count < populationSize)
                {
                    newPopulation.Add(child2);
                }
            }

            population = newPopulation;
        }

        return new OptimizationResult
        {
            BallValveStartDelay = overallBest!.BallValveStartDelay,
            GuideVaneStartDelay = overallBest.GuideVaneStartDelay,
            Fitness = overallBest.Fitness,
            ConvergenceHistory = convergence
        };
    }

    private static OptimizationParams TournamentSelection(List<OptimizationParams> population, Random random)
    {
        var tournamentSize = 3;
        var best = population[random.Next(population.Count)];

        for (int i = 1; i < tournamentSize; i++)
        {
            var competitor = population[random.Next(population.Count)];
            if (competitor.Fitness > best.Fitness)
            {
                best = competitor;
            }
        }

        return best;
    }

    private static (OptimizationParams, OptimizationParams) Crossover(
        OptimizationParams parent1, OptimizationParams parent2, Random random)
    {
        var child1 = new OptimizationParams();
        var child2 = new OptimizationParams();

        if (random.NextDouble() < 0.5)
        {
            child1.BallValveStartDelay = parent1.BallValveStartDelay;
            child2.BallValveStartDelay = parent2.BallValveStartDelay;
        }
        else
        {
            child1.BallValveStartDelay = (parent1.BallValveStartDelay + parent2.BallValveStartDelay) / 2;
            child2.BallValveStartDelay = (parent1.BallValveStartDelay + parent2.BallValveStartDelay) / 2;
        }

        if (random.NextDouble() < 0.5)
        {
            child1.GuideVaneStartDelay = parent1.GuideVaneStartDelay;
            child2.GuideVaneStartDelay = parent2.GuideVaneStartDelay;
        }
        else
        {
            child1.GuideVaneStartDelay = (parent1.GuideVaneStartDelay + parent2.GuideVaneStartDelay) / 2;
            child2.GuideVaneStartDelay = (parent1.GuideVaneStartDelay + parent2.GuideVaneStartDelay) / 2;
        }

        return (child1, child2);
    }

    private static void Mutate(OptimizationParams individual, Random random)
    {
        if (random.NextDouble() < 0.5)
        {
            individual.BallValveStartDelay += (random.NextDouble() - 0.5) * 1.0;
        }
        else
        {
            individual.GuideVaneStartDelay += (random.NextDouble() - 0.5) * 1.0;
        }
    }
}
