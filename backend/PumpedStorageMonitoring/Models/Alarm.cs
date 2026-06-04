namespace PumpedStorageMonitoring.Models;

public class AlarmEvent
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public int? PointId { get; set; }
    public string PointName { get; set; } = string.Empty;
    public AlarmLevel Level { get; set; }
    public string Description { get; set; } = string.Empty;
    public double? CurrentValue { get; set; }
    public double? ThresholdValue { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public bool IsActive { get; set; }
    public bool Acknowledged { get; set; }
}

public class TransientAnalysisResult
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime AnalysisTime { get; set; }
    public UnitOperatingCondition FromCondition { get; set; }
    public UnitOperatingCondition ToCondition { get; set; }
    
    public double SpiralCaseMaxPressure { get; set; }
    public double SpiralCasePressureRiseRate { get; set; }
    public bool SpiralCasePressureExceeded { get; set; }
    
    public double DraftTubeMinPressure { get; set; }
    public double DraftTubePressureDropRate { get; set; }
    public bool DraftTubePressureExceeded { get; set; }
    
    public double MaxRotationalSpeed { get; set; }
    public double SpeedRiseRate { get; set; }
    public bool SpeedExceeded { get; set; }
    
    public double PressurePulsationFrequency { get; set; }
    public double PressurePulsationAmplitude { get; set; }
    
    public bool MeetsGuarantee { get; set; }
    public string Notes { get; set; } = string.Empty;
}

public class ShutdownReport
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime GeneratedTime { get; set; }
    public string TriggerReason { get; set; } = string.Empty;
    public List<AlarmEvent> RelatedAlarms { get; set; } = new();
    public TransientAnalysisResult? TransientData { get; set; }
    public string ReportContent { get; set; } = string.Empty;
}
