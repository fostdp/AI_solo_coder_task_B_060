namespace PumpedStorageMonitoring.Models;

public enum OptimizationAlgorithm
{
    PSO = 0,
    GeneticAlgorithm = 1
}

public enum EquipmentHealthStatus
{
    Normal = 0,
    SlightlyDegraded = 1,
    SlowResponse = 2,
    Jammed = 3,
    Failed = 4
}

public enum CurveFeasibility
{
    FullyExecutable = 0,
    RequiresAdjustment = 1,
    ConditionallyExecutable = 2,
    NotExecutable = 3
}

public class EquipmentHealth
{
    public int PointId { get; set; }
    public string EquipmentName { get; set; } = string.Empty;
    public EquipmentHealthStatus Status { get; set; }
    public double HealthScore { get; set; }
    public double ActualDuration { get; set; }
    public double ExpectedDuration { get; set; }
    public double DelayRatio { get; set; }
    public DateTime LastActionTime { get; set; }
    public string Diagnosis { get; set; } = string.Empty;
}

public class FeasibilityCheckResult
{
    public CurveFeasibility Feasibility { get; set; }
    public List<string> Issues { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public double ExecutabilityScore { get; set; }
    public bool RequiresAdjustment { get; set; }
}

public class SynergisticControlSettings
{
    public OptimizationAlgorithm Algorithm { get; set; } = OptimizationAlgorithm.PSO;
    public int PsoParticleCount { get; set; } = 30;
    public int PsoMaxIterations { get; set; } = 100;
    public double PsoInertiaWeight { get; set; } = 0.729;
    public double PsoCognitiveCoeff { get; set; } = 1.49445;
    public double PsoSocialCoeff { get; set; } = 1.49445;

    public double GaCrossoverRate { get; set; } = 0.7;
    public double GaMutationRate { get; set; } = 0.1;
    public int GaPopulationSize { get; set; } = 50;
    public int GaMaxGenerations { get; set; } = 100;

    public double BallValveOptimalDuration { get; set; } = 8.0;
    public double GuideVaneOptimalDuration { get; set; } = 12.0;
    public double MinOverlapTime { get; set; } = -2.0;
    public double MaxOverlapTime { get; set; } = 5.0;

    public double WeightPressureRise { get; set; } = 0.4;
    public double WeightSpeedRise { get; set; } = 0.4;
    public double WeightTransitionTime { get; set; } = 0.2;

    public double SlowResponseThreshold { get; set; } = 1.3;
    public double JammedThreshold { get; set; } = 2.0;
    public double MaxAllowableDurationRatio { get; set; } = 3.0;
    public double ExecutabilityThreshold { get; set; } = 0.6;
    public int BallValveStatusPointId { get; set; } = 55;
    public int GuideVaneStatusPointId { get; set; } = 56;
    public int BallValveActionFeedbackId { get; set; } = 57;
    public int GuideVaneActionFeedbackId { get; set; } = 58;
}

public class ValveActionSequence
{
    public string Name { get; set; } = string.Empty;
    public double StartTime { get; set; }
    public double Duration { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool IsCritical { get; set; }
}

public class SynergisticControlResult
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime AnalysisTime { get; set; }

    public UnitOperatingCondition FromCondition { get; set; }
    public UnitOperatingCondition ToCondition { get; set; }

    public double OptimalBallValveStartDelay { get; set; }
    public double OptimalGuideVaneStartDelay { get; set; }
    public double OptimalOverlapTime { get; set; }

    public double EstimatedPressureRise { get; set; }
    public double EstimatedSpeedRise { get; set; }
    public double EstimatedTotalTime { get; set; }
    public double FitnessScore { get; set; }

    public List<ValveActionSequence> RecommendedSequence { get; set; } = new();
    public List<double> OptimizationConvergence { get; set; } = new();

    public string Notes { get; set; } = string.Empty;

    public EquipmentHealth? BallValveHealth { get; set; }
    public EquipmentHealth? GuideVaneHealth { get; set; }
    public FeasibilityCheckResult Feasibility { get; set; } = new();
    public List<ValveActionSequence> AdjustedSequence { get; set; } = new();
    public bool WasAdjusted { get; set; }
    public double DynamicPressureRise { get; set; }
    public double DynamicSpeedRise { get; set; }
    public double DynamicTotalTime { get; set; }
    public string AdjustmentReason { get; set; } = string.Empty;
}

public class HistoricalTransitionData
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime TransitionTime { get; set; }
    public UnitOperatingCondition FromCondition { get; set; }
    public UnitOperatingCondition ToCondition { get; set; }

    public double BallValveStartTime { get; set; }
    public double BallValveDuration { get; set; }
    public double GuideVaneStartTime { get; set; }
    public double GuideVaneDuration { get; set; }

    public double ObservedPressureRise { get; set; }
    public double ObservedSpeedRise { get; set; }
    public double ObservedTransitionTime { get; set; }

    public bool MeetsGuarantee { get; set; }
}

public class GanttTask
{
    public string TaskName { get; set; } = string.Empty;
    public double Start { get; set; }
    public double Duration { get; set; }
    public string Color { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}
