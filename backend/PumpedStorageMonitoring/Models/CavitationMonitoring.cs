namespace PumpedStorageMonitoring.Models;

public enum CavitationIntensityLevel
{
    None = 0,
    Mild = 1,
    Moderate = 2,
    Severe = 3,
    Critical = 4
}

public enum OperatingZone
{
    Shutdown = 0,
    LowLoad = 1,
    MidLoad = 2,
    HighLoad = 3,
    Pumping = 4
}

public enum VortexPattern
{
    None = 0,
    VortexRope = 1,
    CavitationBubble = 2,
    Mixed = 3
}

public class CavitationMonitoringResult
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime AnalysisTime { get; set; }

    public double HighFrequencyEnergy { get; set; }
    public double ModulationIndex { get; set; }
    public double CavitationCharacteristicFreq { get; set; }
    public double CavitationIntensity { get; set; }
    public CavitationIntensityLevel IntensityLevel { get; set; }

    public double VortexRopeFreq { get; set; }
    public double VortexRopeAmplitude { get; set; }
    public OperatingZone OperatingZone { get; set; }
    public VortexPattern DetectedPattern { get; set; }
    public double AdaptiveBandStartHz { get; set; }
    public double AdaptiveBandEndHz { get; set; }
    public double CavitationToVortexRatio { get; set; }

    public double DemodulatedAmplitude { get; set; }
    public double BasePressureRms { get; set; }
    public double HighFreqRms { get; set; }

    public bool ExceedsThreshold { get; set; }
    public string RecommendedAction { get; set; } = string.Empty;
    public double SuggestedLoadReduction { get; set; }

    public List<double> DemodulatedSpectrumFreqs { get; set; } = new();
    public List<double> DemodulatedSpectrumAmps { get; set; } = new();
}

public class BubbleCloudAnimationState
{
    public int UnitId { get; set; }
    public bool IsActive { get; set; }
    public double Intensity { get; set; }
    public List<BubbleParticle> Bubbles { get; set; } = new();
}

public class BubbleParticle
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Radius { get; set; }
    public double Opacity { get; set; }
    public double RiseSpeed { get; set; }
    public double HorizontalDrift { get; set; }
}

public class CavitationSettings
{
    public double HighFreqBandStartHz { get; set; } = 100.0;
    public double HighFreqBandEndHz { get; set; } = 500.0;
    public double CavitationCharacteristicFreqHz { get; set; } = 150.0;
    public double ModulationIndexThreshold { get; set; } = 0.15;
    public double IntensityThresholdMild { get; set; } = 0.02;
    public double IntensityThresholdModerate { get; set; } = 0.05;
    public double IntensityThresholdSevere { get; set; } = 0.10;
    public double IntensityThresholdCritical { get; set; } = 0.15;
    public int AnalysisWindowSeconds { get; set; } = 10;
    public int DemodulationDecimation { get; set; } = 10;

    public double LowLoadThresholdPct { get; set; } = 30.0;
    public double MidLoadThresholdPct { get; set; } = 70.0;
    public double VortexRopeFreqMinHz { get; set; } = 0.5;
    public double VortexRopeFreqMaxHz { get; set; } = 5.0;
    public double CavitationVortexRatioThreshold { get; set; } = 0.3;
    public double LowLoadFreqBoostFactor { get; set; } = 2.0;
    public int GuideVaneOpeningPointId { get; set; } = 20;
    public int PowerPointId { get; set; } = 42;
    public double RatedPowerMw { get; set; } = 300.0;
}
