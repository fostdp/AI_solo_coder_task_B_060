namespace PumpedStorageMonitoring.Models;

public enum OscillationSource
{
    Unknown = 0,
    PurelyElectrical = 1,
    PurelyMechanical = 2,
    Mixed = 3
}

public class TorsionalVibrationSettings
{
    public double ShaftStiffness { get; set; } = 8.5e6;
    public double ShaftDamping { get; set; } = 1500.0;
    public double InertiaGenerator { get; set; } = 12500.0;
    public double InertiaTurbine { get; set; } = 8500.0;
    public double NominalTorque { get; set; } = 4.77e6;
    public double FatigueLimitTorque { get; set; } = 1.5e6;
    public double WarningTorqueRatio { get; set; } = 0.7;
    public double AlarmTorqueRatio { get; set; } = 0.9;
    public int ObserverGain { get; set; } = 10;
    public int AnalysisWindowSeconds { get; set; } = 5;
    public double FatigueStrengthCoefficient { get; set; } = 1.2e12;
    public double FatigueExponent { get; set; } = 5.0;
    public double DesignLifeCycles { get; set; } = 1e8;

    public int VoltagePointId { get; set; } = 45;
    public int CurrentPointId { get; set; } = 46;
    public int PowerFactorPointId { get; set; } = 47;
    public double ElectricalCoherenceThreshold { get; set; } = 0.85;
    public double PhaseDiffThreshold { get; set; } = 15.0;
    public double PfVariationThreshold { get; set; } = 0.02;
    public double ElectricalAttenuationFactor { get; set; } = 0.1;
    public double MixedAttenuationFactor { get; set; } = 0.5;
}

public class TorsionalVibrationResult
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime AnalysisTime { get; set; }

    public double InstantaneousTorque { get; set; }
    public double TorqueOscillationAmplitude { get; set; }
    public double TorqueOscillationFreq { get; set; }
    public double ShaftTwistAngle { get; set; }
    public double VibrationEnergy { get; set; }

    public double TorqueRatio { get; set; }
    public PointStatus Status { get; set; }

    public double FatigueDamageAccumulated { get; set; }
    public double LifeConsumptionPercent { get; set; }
    public double EstimatedRemainingLifeHours { get; set; }

    public double ObservedNaturalFreq { get; set; }
    public double DampingRatioEstimated { get; set; }

    public OscillationSource OscillationSource { get; set; }
    public double ElectricalCoherence { get; set; }
    public double SpeedPowerPhaseDiff { get; set; }
    public double PowerFactorVariation { get; set; }
    public double MechanicalComponentRatio { get; set; }
    public double OriginalOscillationAmp { get; set; }
    public double CorrectedOscillationAmp { get; set; }

    public List<double> TorqueWaveformTimes { get; set; } = new();
    public List<double> TorqueWaveformValues { get; set; } = new();
    public List<double> SpectrumFreqs { get; set; } = new();
    public List<double> SpectrumAmps { get; set; } = new();

    public string RecommendedAction { get; set; } = string.Empty;
}

public class VirtualShaftMeasurement
{
    public int UnitId { get; set; }
    public DateTime Timestamp { get; set; }
    public double EstimatedTorque { get; set; }
    public double EstimatedTwist { get; set; }
    public double EstimatedShearStress { get; set; }
    public double PowerOscillation { get; set; }
    public double SpeedOscillation { get; set; }
}

public class ShaftLifePrediction
{
    public int UnitId { get; set; }
    public DateTime PredictionTime { get; set; }
    public double TotalDamageRatio { get; set; }
    public double RemainingLifeHours { get; set; }
    public double RemainingLifeYears { get; set; }
    public double CriticalCycleCount { get; set; }
    public double FatigueSafetyFactor { get; set; }
    public string RiskLevel { get; set; } = string.Empty;
}
