using PumpedStorageMonitoring.Core.Models;

namespace TorsionalObserver.Models;

public enum OscillationSource
{
    Unknown = 0,
    PurelyElectrical = 1,
    PurelyMechanical = 2,
    Mixed = 3
}

public class TorsionalVibrationSettings
{
    public int AnalysisWindowSeconds { get; set; } = 10;
    public double SamplingRate { get; set; } = 1000.0;

    public double ShaftStiffnessNmPerRad { get; set; } = 1.0e7;
    public double MomentOfInertiaKgM2 { get; set; } = 50000.0;
    public double RatedTorqueNm { get; set; } = 2.0e6;
    public double FatigueLimitNm { get; set; } = 5.0e5;

    public double WarningThresholdRatio { get; set; } = 0.3;
    public double AlarmThresholdRatio { get; set; } = 0.5;
    public double CriticalThresholdRatio { get; set; } = 0.8;

    public double ElectricalCoherenceThreshold { get; set; } = 0.85;
    public double PhaseDiffThreshold { get; set; } = 15.0;
    public double PfVariationThreshold { get; set; } = 0.02;
    public double ElectricalAttenuationFactor { get; set; } = 0.1;
    public double MixedAttenuationFactor { get; set; } = 0.5;

    public int SpeedPointId { get; set; } = 40;
    public int PowerPointId { get; set; } = 42;
    public int VoltagePointId { get; set; } = 45;
    public int CurrentPointId { get; set; } = 46;
    public int PowerFactorPointId { get; set; } = 47;
}

public class TorsionalVibrationResult
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime AnalysisTime { get; set; }

    public double OscillationAmplitudeNm { get; set; }
    public double MeanTorqueNm { get; set; }
    public double OscillationFrequencyHz { get; set; }
    public double DampingRatio { get; set; }

    public OscillationSource OscillationSource { get; set; }
    public double ElectricalCoherence { get; set; }
    public double SpeedPowerPhaseDiff { get; set; }
    public double PowerFactorVariation { get; set; }
    public double MechanicalComponentRatio { get; set; }
    public double OriginalOscillationAmp { get; set; }
    public double CorrectedOscillationAmp { get; set; }

    public double FatigueDamageCumulative { get; set; }
    public double FatigueDamageRatePerHour { get; set; }
    public double RemainingUsefulLifeHours { get; set; }
    public double LifeConsumptionPercentage { get; set; }

    public bool ExceedsWarning { get; set; }
    public bool ExceedsAlarm { get; set; }
    public bool ExceedsCritical { get; set; }

    public List<double> TorqueWaveform { get; set; } = new();
    public List<double> TimeStampsSec { get; set; } = new();
    public List<double> SpectrumFreqs { get; set; } = new();
    public List<double> SpectrumAmps { get; set; } = new();

    public string RecommendedAction { get; set; } = string.Empty;
}

public class ObserverState
{
    public double EstimatedTorque { get; set; }
    public double EstimatedTwistAngle { get; set; }
    public double[] GainMatrix { get; set; } = new double[2];
    public DateTime LastUpdate { get; set; }
}
