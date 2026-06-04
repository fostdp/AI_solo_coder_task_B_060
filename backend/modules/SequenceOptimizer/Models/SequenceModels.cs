using PumpedStorageMonitoring.Core.Models;

namespace SequenceOptimizer.Models;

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
    public double DelayRatio { get; set; }
    public string Diagnosis { get; set; } = string.Empty;
}

public class FeasibilityCheckResult
{
    public CurveFeasibility Feasibility { get; set; }
    public double FeasibilityScore { get; set; }
    public List<string> Issues { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public class SynergisticSequence
{
    public double BallValveDuration { get; set; }
    public double GuideVaneDuration { get; set; }
    public double BallValveStartDelay { get; set; }
    public double GuideVaneStartDelay { get; set; }
    public double PressureRise { get; set; }
    public double SpeedRise { get; set; }
    public double TotalTime { get; set; }
}

public class OptimizationTarget
{
    public double WeightPressure { get; set; } = 0.4;
    public double WeightSpeed { get; set; } = 0.4;
    public double WeightTime { get; set; } = 0.2;
}

public class SynergisticControlSettings
{
    public int PopulationSize { get; set; } = 50;
    public int MaxIterations { get; set; } = 100;
    public double InertiaWeight { get; set; } = 0.729;
    public double CognitiveCoefficient { get; set; } = 1.49445;
    public double SocialCoefficient { get; set; } = 1.49445;

    public double MinBallValveDuration { get; set; } = 5.0;
    public double MaxBallValveDuration { get; set; } = 60.0;
    public double MinGuideVaneDuration { get; set; } = 3.0;
    public double MaxGuideVaneDuration { get; set; } = 30.0;

    public double MaxAllowedPressureRise { get; set; } = 25.0;
    public double MaxAllowedSpeedRise { get; set; } = 30.0;

    public double SlowResponseThreshold { get; set; } = 1.3;
    public double JammedThreshold { get; set; } = 2.0;
    public double MaxAllowableDurationRatio { get; set; } = 3.0;
    public double ExecutabilityThreshold { get; set; } = 0.6;

    public int BallValveDurationPointId { get; set; } = 55;
    public int GuideVaneDurationPointId { get; set; } = 56;
    public int BallValvePressurePointId { get; set; } = 57;
    public int GuideVanePressurePointId { get; set; } = 58;
}

public class HistoricalTransitionData
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public string TransitionType { get; set; } = string.Empty;
    public double Head { get; set; }
    public double BallValveDuration { get; set; }
    public double GuideVaneDuration { get; set; }
    public double BallValveStartDelay { get; set; }
    public double GuideVaneStartDelay { get; set; }
    public double PressureRise { get; set; }
    public double SpeedRise { get; set; }
    public DateTime TransitionTime { get; set; }
}

public class SynergisticControlResult
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime OptimizationTime { get; set; }
    public TransitionType TransitionType { get; set; }
    public double Head { get; set; }

    public SynergisticSequence OptimalSequence { get; set; } = new();
    public double FitnessScore { get; set; }
    public int IterationsUsed { get; set; }
    public bool Converged { get; set; }

    public EquipmentHealth? BallValveHealth { get; set; }
    public EquipmentHealth? GuideVaneHealth { get; set; }
    public CurveFeasibility Feasibility { get; set; }
    public SynergisticSequence? AdjustedSequence { get; set; }
    public bool WasAdjusted { get; set; }
    public double DynamicPressureRise { get; set; }
    public double DynamicSpeedRise { get; set; }
    public double DynamicTotalTime { get; set; }
    public string AdjustmentReason { get; set; } = string.Empty;

    public List<SynergisticSequence> ParetoFront { get; set; } = new();
}

public class OptimizationRequest : PumpedStorageMonitoring.MessageQueue.IRequest<SynergisticControlResult>
{
    public int UnitId { get; set; }
    public TransitionType TransitionType { get; set; }
    public double Head { get; set; }
    public List<HistoricalTransitionData> HistoryData { get; set; } = new();
    public List<MeasurementData> EquipmentStatus { get; set; } = new();
    public OptimizationTarget? Target { get; set; }
}
