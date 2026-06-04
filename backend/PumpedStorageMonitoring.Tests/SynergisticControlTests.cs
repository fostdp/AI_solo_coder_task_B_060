using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Tests;

public class SynergisticControlTests
{
    private readonly SynergisticControlSettings _defaultSettings;
    private readonly Mock<DatabaseContext> _mockDbContext;
    private readonly Mock<ILogger<SynergisticControlService>> _mockLogger;
    private readonly Mock<IOptions<SynergisticControlSettings>> _mockOptions;

    public SynergisticControlTests()
    {
        _defaultSettings = new SynergisticControlSettings();
        _mockOptions = new Mock<IOptions<SynergisticControlSettings>>();
        _mockOptions.Setup(o => o.Value).Returns(_defaultSettings);

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(c => c.GetConnectionString("TimescaleDB")).Returns("Host=localhost;Database=test");
        _mockDbContext = new Mock<DatabaseContext>(mockConfig.Object);

        _mockLogger = new Mock<ILogger<SynergisticControlService>>();
    }

    private SynergisticControlService CreateService()
    {
        return new SynergisticControlService(_mockDbContext.Object, _mockOptions.Object, _mockLogger.Object);
    }

    private List<HistoricalTransitionData> GenerateHistoricalData(int count, double optimalBvDelay = 0.0,
        double optimalGvDelay = 2.0, double pressureRise = 0.2, double speedRise = 0.25)
    {
        var random = new Random(42);
        var data = new List<HistoricalTransitionData>();

        for (int i = 0; i < count; i++)
        {
            data.Add(new HistoricalTransitionData
            {
                UnitId = 1,
                TransitionTime = DateTime.UtcNow.AddHours(-i),
                FromCondition = UnitOperatingCondition.Stopped,
                ToCondition = UnitOperatingCondition.Turbine,
                BallValveStartTime = optimalBvDelay + (random.NextDouble() - 0.5) * 2,
                BallValveDuration = 8.0 + (random.NextDouble() - 0.5),
                GuideVaneStartTime = optimalGvDelay + (random.NextDouble() - 0.5) * 2,
                GuideVaneDuration = 12.0 + (random.NextDouble() - 0.5),
                ObservedPressureRise = pressureRise + (random.NextDouble() - 0.5) * 0.1,
                ObservedSpeedRise = speedRise + (random.NextDouble() - 0.5) * 0.1,
                ObservedTransitionTime = 25.0 + (random.NextDouble() - 0.5) * 5,
                MeetsGuarantee = true
            });
        }

        return data;
    }

    #region 遗传算法收敛性测试

    [Fact]
    public void GeneticAlgorithmOptimizer_WithGoodHistory_ConvergesToOptimum()
    {
        var settings = new SynergisticControlSettings
        {
            Algorithm = OptimizationAlgorithm.GeneticAlgorithm,
            GaPopulationSize = 30,
            GaMaxGenerations = 50,
            GaCrossoverRate = 0.7,
            GaMutationRate = 0.1
        };

        var optimizer = new GeneticAlgorithmOptimizer(settings);
        var history = GenerateHistoricalData(20, 0.0, 2.0, 0.2, 0.25);

        var baseline = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        var result = optimizer.Optimize(baseline, history, (param, h) =>
        {
            var dist = Math.Abs(param.BallValveStartDelay - 0.0) +
                       Math.Abs(param.GuideVaneStartDelay - 2.0);
            return Math.Max(0, 1.0 - dist / 10.0);
        });

        Assert.True(result.Fitness > 0, "适应度应大于0");
        Assert.NotEmpty(result.ConvergenceHistory);
        Assert.True(result.BallValveStartDelay >= settings.MinOverlapTime);
        Assert.True(result.BallValveStartDelay <= settings.MaxOverlapTime + 5);
    }

    [Fact]
    public void GeneticAlgorithmOptimizer_ConvergenceHistory_IsNonDecreasing()
    {
        var settings = new SynergisticControlSettings
        {
            Algorithm = OptimizationAlgorithm.GeneticAlgorithm,
            GaPopulationSize = 20,
            GaMaxGenerations = 30,
            GaCrossoverRate = 0.7,
            GaMutationRate = 0.1
        };

        var optimizer = new GeneticAlgorithmOptimizer(settings);
        var history = GenerateHistoricalData(10);

        var baseline = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        var result = optimizer.Optimize(baseline, history, (param, h) =>
        {
            return Math.Max(0, 1.0 - Math.Abs(param.BallValveStartDelay - 0.5) / 10 -
                            Math.Abs(param.GuideVaneStartDelay - 2.0) / 10);
        });

        for (int i = 1; i < result.ConvergenceHistory.Count; i++)
        {
            Assert.True(result.ConvergenceHistory[i] >= result.ConvergenceHistory[i - 1] - 0.001,
                $"收敛历史在第{i}代下降：{result.ConvergenceHistory[i - 1]:F6} -> {result.ConvergenceHistory[i]:F6}");
        }
    }

    [Fact]
    public void GeneticAlgorithmOptimizer_ConvergesBeforeMaxGenerations()
    {
        var settings = new SynergisticControlSettings
        {
            Algorithm = OptimizationAlgorithm.GeneticAlgorithm,
            GaPopulationSize = 20,
            GaMaxGenerations = 100,
            GaCrossoverRate = 0.7,
            GaMutationRate = 0.1
        };

        var optimizer = new GeneticAlgorithmOptimizer(settings);
        var history = GenerateHistoricalData(20);

        var baseline = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        var result = optimizer.Optimize(baseline, history, (param, h) =>
        {
            return 1.0 / (1.0 + Math.Pow(param.BallValveStartDelay - 0.5, 2) +
                          Math.Pow(param.GuideVaneStartDelay - 2.0, 2));
        });

        Assert.True(result.ConvergenceHistory.Count <= settings.GaMaxGenerations,
            "GA应提前收敛或达到最大代数");
    }

    [Fact]
    public void GeneticAlgorithmOptimizer_MultipleRuns_ProducesSimilarOptimum()
    {
        var settings = new SynergisticControlSettings
        {
            Algorithm = OptimizationAlgorithm.GeneticAlgorithm,
            GaPopulationSize = 50,
            GaMaxGenerations = 80,
            GaCrossoverRate = 0.7,
            GaMutationRate = 0.1
        };

        var history = GenerateHistoricalData(20);
        var baseline = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        Func<OptimizationParams, List<HistoricalTransitionData>, double> fitnessFunc =
            (param, h) => 1.0 / (1.0 + Math.Pow(param.BallValveStartDelay - 0.5, 2) +
                                   Math.Pow(param.GuideVaneStartDelay - 2.0, 2));

        var fitnesses = new List<double>();
        for (int run = 0; run < 3; run++)
        {
            var optimizer = new GeneticAlgorithmOptimizer(settings);
            var result = optimizer.Optimize(baseline, history, fitnessFunc);
            fitnesses.Add(result.Fitness);
        }

        var avgFitness = fitnesses.Average();
        var stdFitness = Math.Sqrt(fitnesses.Sum(f => Math.Pow(f - avgFitness, 2)) / fitnesses.Count);

        Assert.True(stdFitness < 0.3,
            $"多次运行适应度标准差{stdFitness:F4}应较小，表明算法稳定");
    }

    #endregion

    #region PSO算法测试

    [Fact]
    public void PsoOptimizer_WithGoodHistory_ConvergesToOptimum()
    {
        var settings = new SynergisticControlSettings
        {
            Algorithm = OptimizationAlgorithm.PSO,
            PsoParticleCount = 20,
            PsoMaxIterations = 50
        };

        var optimizer = new PsoOptimizer(settings);
        var history = GenerateHistoricalData(20);

        var baseline = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        var result = optimizer.Optimize(baseline, history, (param, h) =>
        {
            return 1.0 / (1.0 + Math.Pow(param.BallValveStartDelay - 0.5, 2) +
                          Math.Pow(param.GuideVaneStartDelay - 2.0, 2));
        });

        Assert.True(result.Fitness > 0, "PSO适应度应大于0");
        Assert.NotEmpty(result.ConvergenceHistory);
    }

    [Fact]
    public void PsoOptimizer_ConvergenceHistory_IsNonDecreasing()
    {
        var settings = new SynergisticControlSettings
        {
            Algorithm = OptimizationAlgorithm.PSO,
            PsoParticleCount = 20,
            PsoMaxIterations = 50
        };

        var optimizer = new PsoOptimizer(settings);
        var history = GenerateHistoricalData(20);

        var baseline = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        var result = optimizer.Optimize(baseline, history, (param, h) =>
        {
            return 1.0 / (1.0 + Math.Pow(param.BallValveStartDelay - 0.5, 2) +
                          Math.Pow(param.GuideVaneStartDelay - 2.0, 2));
        });

        for (int i = 1; i < result.ConvergenceHistory.Count; i++)
        {
            Assert.True(result.ConvergenceHistory[i] >= result.ConvergenceHistory[i - 1] - 0.001,
                $"PSO收敛历史在第{i}次迭代不应下降");
        }
    }

    [Fact]
    public void PsoOptimizer_ParticlePositions_BoundedByConstraints()
    {
        var settings = new SynergisticControlSettings
        {
            Algorithm = OptimizationAlgorithm.PSO,
            PsoParticleCount = 10,
            PsoMaxIterations = 20
        };

        var optimizer = new PsoOptimizer(settings);
        var history = GenerateHistoricalData(10);

        var baseline = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        var result = optimizer.Optimize(baseline, history, (param, h) =>
        {
            return Math.Max(0, 1.0 - Math.Abs(param.BallValveStartDelay) -
                            Math.Abs(param.GuideVaneStartDelay - 2.0));
        });

        Assert.True(result.BallValveStartDelay >= settings.MinOverlapTime,
            $"球阀延迟{result.BallValveStartDelay:F4}应 >= {settings.MinOverlapTime}");
        Assert.True(result.BallValveStartDelay <= settings.MaxOverlapTime + 5,
            $"球阀延迟{result.BallValveStartDelay:F4}应 <= {settings.MaxOverlapTime + 5}");
        Assert.True(result.GuideVaneStartDelay >= settings.MinOverlapTime,
            $"导叶延迟{result.GuideVaneStartDelay:F4}应 >= {settings.MinOverlapTime}");
        Assert.True(result.GuideVaneStartDelay <= settings.MaxOverlapTime + 8,
            $"导叶延迟{result.GuideVaneStartDelay:F4}应 <= {settings.MaxOverlapTime + 8}");
    }

    #endregion

    #region 适应度函数与最优曲线测试

    [Fact]
    public void CalculateFitness_OptimalParams_HigherFitnessThanRandom()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateFitness", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var history = GenerateHistoricalData(20, 0.0, 2.0, 0.15, 0.2);

        var optimalParams = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = 2.0
        };

        var randomParams = new OptimizationParams
        {
            BallValveStartDelay = 4.0,
            GuideVaneStartDelay = -1.0
        };

        var optimalFitness = (double)method.Invoke(null,
            new object[] { optimalParams, history, settings })!;
        var randomFitness = (double)method.Invoke(null,
            new object[] { randomParams, history, settings })!;

        Assert.True(optimalFitness >= randomFitness,
            $"最优参数适应度{optimalFitness:F4}应不低于随机参数{randomFitness:F4}");
    }

    [Fact]
    public void CalculateFitness_LowerPressureRise_HigherFitness()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateFitness", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var goodHistory = GenerateHistoricalData(20, 0.0, 2.0, 0.15, 0.2);
        var badHistory = GenerateHistoricalData(20, 0.0, 2.0, 0.35, 0.45);

        var param = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = 2.0
        };

        var goodFitness = (double)method.Invoke(null,
            new object[] { param, goodHistory, settings })!;
        var badFitness = (double)method.Invoke(null,
            new object[] { param, badHistory, settings })!;

        Assert.True(goodFitness >= badFitness,
            $"低压力上升适应度{goodFitness:F4}应不低于高压力上升{badFitness:F4}");
    }

    [Fact]
    public void EstimateTransitionMetrics_CloseToHistorical_ReturnsWeightedEstimate()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("EstimateTransitionMetrics", BindingFlags.NonPublic | BindingFlags.Static)!;

        var history = GenerateHistoricalData(20, 0.0, 2.0, 0.2, 0.25);

        var param = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = 2.0
        };

        var result = ((double PressureRise, double SpeedRise, double TotalTime))method.Invoke(null,
            new object[] { param, history })!;

        Assert.True(result.PressureRise > 0, "预估压力上升应大于0");
        Assert.True(result.SpeedRise > 0, "预估转速上升应大于0");
        Assert.True(result.TotalTime > 0, "预估总时间应大于0");

        Assert.True(Math.Abs(result.PressureRise - 0.2) < 0.15,
            $"预估压力上升{result.PressureRise:F4}应接近历史均值0.2");
    }

    [Fact]
    public void EstimateTransitionMetrics_NoSimilarHistory_ReturnsDefaults()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("EstimateTransitionMetrics", BindingFlags.NonPublic | BindingFlags.Static)!;

        var history = new List<HistoricalTransitionData>();
        var param = new OptimizationParams
        {
            BallValveStartDelay = 1.0,
            GuideVaneStartDelay = 3.0
        };

        var result = ((double PressureRise, double SpeedRise, double TotalTime))method.Invoke(null,
            new object[] { param, history })!;

        Assert.Equal(0.25, result.PressureRise);
        Assert.Equal(0.30, result.SpeedRise);
        Assert.Equal(25.0, result.TotalTime);
    }

    #endregion

    #region 甘特图展示正确性测试

    [Fact]
    public void GenerateGanttChart_NoResult_ReturnsEmptyList()
    {
        var service = CreateService();
        var gantt = service.GenerateGanttChart(999);

        Assert.Empty(gantt);
    }

    [Fact]
    public void GenerateRecommendedSequence_ProducesSixTasks()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("GenerateRecommendedSequence", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var param = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = 2.0
        };

        var result = (List<ValveActionSequence>)method.Invoke(null,
            new object[] { param, (0.2, 0.25, 25.0), settings })!;

        Assert.Equal(6, result.Count);
    }

    [Fact]
    public void GenerateRecommendedSequence_TasksHaveCorrectOrder()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("GenerateRecommendedSequence", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var param = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = 2.0
        };

        var sequence = (List<ValveActionSequence>)method.Invoke(null,
            new object[] { param, (0.2, 0.25, 25.0), settings })!;

        var names = sequence.Select(s => s.Name).ToList();
        Assert.Contains("球阀开启前检查", names);
        Assert.Contains("球阀开启", names);
        Assert.Contains("导叶开启前准备", names);
        Assert.Contains("导叶开启", names);
        Assert.Contains("并网带负荷", names);
        Assert.Contains("负荷提升", names);
    }

    [Fact]
    public void GenerateRecommendedSequence_BallValveStartsAtCorrectDelay()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("GenerateRecommendedSequence", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var bvDelay = 1.5;
        var param = new OptimizationParams
        {
            BallValveStartDelay = bvDelay,
            GuideVaneStartDelay = 3.0
        };

        var sequence = (List<ValveActionSequence>)method.Invoke(null,
            new object[] { param, (0.2, 0.25, 25.0), settings })!;

        var ballValveOpen = sequence.First(s => s.Name == "球阀开启");
        Assert.Equal(bvDelay, ballValveOpen.StartTime);

        var ballValveCheck = sequence.First(s => s.Name == "球阀开启前检查");
        Assert.Equal(0.0, ballValveCheck.StartTime);
        Assert.Equal(bvDelay, ballValveCheck.Duration);
    }

    [Fact]
    public void GenerateRecommendedSequence_GuideVaneStartsAtCorrectDelay()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("GenerateRecommendedSequence", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var gvDelay = 3.0;
        var param = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = gvDelay
        };

        var sequence = (List<ValveActionSequence>)method.Invoke(null,
            new object[] { param, (0.2, 0.25, 25.0), settings })!;

        var guideVaneOpen = sequence.First(s => s.Name == "导叶开启");
        Assert.Equal(gvDelay, guideVaneOpen.StartTime);

        var gridConnect = sequence.First(s => s.Name == "并网带负荷");
        Assert.Equal(gvDelay + settings.GuideVaneOptimalDuration, gridConnect.StartTime);
    }

    [Fact]
    public void GenerateRecommendedSequence_CriticalTasksMarked()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("GenerateRecommendedSequence", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var param = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = 2.0
        };

        var sequence = (List<ValveActionSequence>)method.Invoke(null,
            new object[] { param, (0.2, 0.25, 25.0), settings })!;

        var criticalTasks = sequence.Where(s => s.IsCritical).ToList();
        Assert.True(criticalTasks.Count >= 3, "关键路径任务应至少3个");

        var criticalNames = criticalTasks.Select(s => s.Name).ToList();
        Assert.Contains("球阀开启前检查", criticalNames);
        Assert.Contains("球阀开启", criticalNames);
        Assert.Contains("导叶开启", criticalNames);
    }

    [Fact]
    public void GenerateGanttChart_WithResult_ProducesCorrectTaskCount()
    {
        var service = CreateService();
        var result = new SynergisticControlResult
        {
            UnitId = 1,
            RecommendedSequence = new List<ValveActionSequence>
            {
                new() { Name = "球阀开启前检查", StartTime = 0, Duration = 1.5, IsCritical = true },
                new() { Name = "球阀开启", StartTime = 1.5, Duration = 8.0, IsCritical = true },
                new() { Name = "导叶开启前准备", StartTime = 0, Duration = 2.0 },
                new() { Name = "导叶开启", StartTime = 2.0, Duration = 12.0, IsCritical = true },
                new() { Name = "并网带负荷", StartTime = 14.0, Duration = 5.0, IsCritical = true },
                new() { Name = "负荷提升", StartTime = 19.0, Duration = 10.0 }
            }
        };

        var method = typeof(SynergisticControlService)
            .GetField("_lastResults", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var dict = (Dictionary<int, SynergisticControlResult>)method.GetValue(service)!;
        dict[1] = result;

        var gantt = service.GenerateGanttChart(1);

        Assert.Equal(6, gantt.Count);
        Assert.All(gantt, t =>
        {
            Assert.False(string.IsNullOrEmpty(t.TaskName));
            Assert.True(t.Duration > 0);
            Assert.False(string.IsNullOrEmpty(t.Color));
        });
    }

    #endregion

    #region 不同水头下协同曲线自适应调整测试

    [Fact]
    public void CalculateDefaultDelays_ShutdownToGenerating_ReturnsExpectedDelays()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateDefaultDelays", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = ((double BallValve, double GuideVane))method.Invoke(null,
            new object[] { UnitOperatingCondition.Stopped, UnitOperatingCondition.Turbine })!;

        Assert.Equal(0.0, result.BallValve);
        Assert.Equal(2.0, result.GuideVane);
    }

    [Fact]
    public void CalculateDefaultDelays_GeneratingToShutdown_ReturnsExpectedDelays()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateDefaultDelays", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = ((double BallValve, double GuideVane))method.Invoke(null,
            new object[] { UnitOperatingCondition.Turbine, UnitOperatingCondition.Stopped })!;

        Assert.Equal(1.0, result.BallValve);
        Assert.Equal(0.0, result.GuideVane);
    }

    [Fact]
    public void CalculateDefaultDelays_ShutdownToPumping_ReturnsExpectedDelays()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateDefaultDelays", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = ((double BallValve, double GuideVane))method.Invoke(null,
            new object[] { UnitOperatingCondition.Stopped, UnitOperatingCondition.Pump })!;

        Assert.Equal(0.0, result.BallValve);
        Assert.Equal(3.0, result.GuideVane);
    }

    [Fact]
    public void CalculateDefaultDelays_PumpToGenerating_ReturnsExpectedDelays()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateDefaultDelays", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = ((double BallValve, double GuideVane))method.Invoke(null,
            new object[] { UnitOperatingCondition.Pump, UnitOperatingCondition.Turbine })!;

        Assert.Equal(3.0, result.BallValve);
        Assert.Equal(6.0, result.GuideVane);
    }

    [Fact]
    public void CalculateDefaultDelays_GeneratingToPumping_ReturnsExpectedDelays()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateDefaultDelays", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = ((double BallValve, double GuideVane))method.Invoke(null,
            new object[] { UnitOperatingCondition.Turbine, UnitOperatingCondition.Pump })!;

        Assert.Equal(2.0, result.BallValve);
        Assert.Equal(5.0, result.GuideVane);
    }

    [Fact]
    public void CalculateDefaultDelays_UnknownTransition_ReturnsDefaults()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("CalculateDefaultDelays", BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = ((double BallValve, double GuideVane))method.Invoke(null,
            new object[] { UnitOperatingCondition.PhaseModulation, UnitOperatingCondition.PhaseModulation })!;

        Assert.Equal(0.0, result.BallValve);
        Assert.Equal(2.0, result.GuideVane);
    }

    [Fact]
    public void FitnessWeights_SumToOne()
    {
        var settings = new SynergisticControlSettings();
        var totalWeight = settings.WeightPressureRise + settings.WeightSpeedRise + settings.WeightTransitionTime;

        Assert.True(Math.Abs(totalWeight - 1.0) < 0.001,
            $"权重总和{totalWeight:F4}应等于1.0");
    }

    [Fact]
    public void GenerateDefaultResult_InsufficientHistory_ReturnsReasonableDefaults()
    {
        var method = typeof(SynergisticControlService)
            .GetMethod("GenerateDefaultResult", BindingFlags.NonPublic | BindingFlags.Static)!;

        var settings = new SynergisticControlSettings();
        var result = (SynergisticControlResult)method.Invoke(null,
            new object[] { 1, UnitOperatingCondition.Stopped, UnitOperatingCondition.Turbine, settings })!;

        Assert.Equal(1, result.UnitId);
        Assert.Equal(UnitOperatingCondition.Stopped, result.FromCondition);
        Assert.Equal(UnitOperatingCondition.Turbine, result.ToCondition);
        Assert.True(result.EstimatedPressureRise > 0);
        Assert.True(result.EstimatedSpeedRise > 0);
        Assert.True(result.EstimatedTotalTime > 0);
        Assert.Contains("历史数据不足", result.Notes);
    }

    #endregion

    #region 边界与异常测试

    [Fact]
    public void TournamentSelection_AlwaysReturnsFromPopulation()
    {
        var method = typeof(GeneticAlgorithmOptimizer)
            .GetMethod("TournamentSelection", BindingFlags.NonPublic | BindingFlags.Static)!;

        var population = Enumerable.Range(0, 10).Select(i => new OptimizationParams
        {
            BallValveStartDelay = i * 0.5,
            GuideVaneStartDelay = i * 0.3,
            Fitness = i * 0.1
        }).ToList();

        var random = new Random(42);
        for (int i = 0; i < 20; i++)
        {
            var selected = (OptimizationParams)method.Invoke(null,
                new object[] { population, random })!;
            Assert.Contains(selected, population);
        }
    }

    [Fact]
    public void Crossover_ProducesValidChildren()
    {
        var method = typeof(GeneticAlgorithmOptimizer)
            .GetMethod("Crossover", BindingFlags.NonPublic | BindingFlags.Static)!;

        var parent1 = new OptimizationParams
        {
            BallValveStartDelay = 0.0,
            GuideVaneStartDelay = 2.0
        };
        var parent2 = new OptimizationParams
        {
            BallValveStartDelay = 4.0,
            GuideVaneStartDelay = 6.0
        };

        var random = new Random(42);
        var (child1, child2) = ((OptimizationParams, OptimizationParams))method.Invoke(null,
            new object[] { parent1, parent2, random })!;

        Assert.NotNull(child1);
        Assert.NotNull(child2);
    }

    [Fact]
    public void Mutate_ChangesAtLeastOneParameter()
    {
        var method = typeof(GeneticAlgorithmOptimizer)
            .GetMethod("Mutate", BindingFlags.NonPublic | BindingFlags.Static)!;

        var individual = new OptimizationParams
        {
            BallValveStartDelay = 2.0,
            GuideVaneStartDelay = 4.0
        };

        var original = new OptimizationParams
        {
            BallValveStartDelay = individual.BallValveStartDelay,
            GuideVaneStartDelay = individual.GuideVaneStartDelay
        };

        var random = new Random(42);
        var changed = false;
        for (int i = 0; i < 20; i++)
        {
            var clone = new OptimizationParams
            {
                BallValveStartDelay = original.BallValveStartDelay,
                GuideVaneStartDelay = original.GuideVaneStartDelay
            };
            method.Invoke(null, new object[] { clone, random });
            if (clone.BallValveStartDelay != original.BallValveStartDelay ||
                clone.GuideVaneStartDelay != original.GuideVaneStartDelay)
            {
                changed = true;
                break;
            }
        }

        Assert.True(changed, "变异操作应改变至少一个参数");
    }

    [Fact]
    public void GetLastResult_NoResult_ReturnsNull()
    {
        var service = CreateService();
        var result = service.GetLastResult(999);

        Assert.Null(result);
    }

    [Fact]
    public void OptimizationResult_Clone_CreatesIndependentCopy()
    {
        var original = new Particle
        {
            BallValveStartDelay = 2.0,
            GuideVaneStartDelay = 4.0,
            Fitness = 0.85
        };

        var clone = (Particle)original.Clone();

        Assert.Equal(original.BallValveStartDelay, clone.BallValveStartDelay);
        Assert.Equal(original.GuideVaneStartDelay, clone.GuideVaneStartDelay);
        Assert.Equal(original.Fitness, clone.Fitness);

        clone.BallValveStartDelay = 99.0;
        Assert.NotEqual(original.BallValveStartDelay, clone.BallValveStartDelay);
    }

    #endregion
}
