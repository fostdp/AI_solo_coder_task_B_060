namespace PumpedStorageMonitoring.Models;

public class Unit
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public UnitOperatingCondition CurrentCondition { get; set; }
    public UnitOperatingCondition? TargetCondition { get; set; }
    public DateTime? ConditionChangeTime { get; set; }
    public bool IsInTransition { get; set; }
}

public class UnitStatus
{
    public int UnitId { get; set; }
    public string UnitName { get; set; } = string.Empty;
    public UnitOperatingCondition CurrentCondition { get; set; }
    public bool IsInTransition { get; set; }
    public int AlarmCount { get; set; }
    public int WarningCount { get; set; }
    public List<PointCurrentValue> CurrentValues { get; set; } = new();
}
