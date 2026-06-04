namespace PumpedStorageMonitoring.Models;

public class MeasurementPoint
{
    public int Id { get; set; }
    public int UnitId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public MeasurementPointType Type { get; set; }
    public double SteadyStateValue { get; set; }
    public double WarningThreshold { get; set; }
    public double AlarmThreshold { get; set; }
    public double TripThreshold { get; set; }
    public string Unit { get; set; } = string.Empty;
    public double PositionX { get; set; }
    public double PositionY { get; set; }
    public int ModbusAddress { get; set; }
    public double ScalingFactor { get; set; } = 1.0;
    public double Offset { get; set; } = 0.0;
}

public class MeasurementData
{
    public long Id { get; set; }
    public int PointId { get; set; }
    public int UnitId { get; set; }
    public DateTime Timestamp { get; set; }
    public double Value { get; set; }
    public PointStatus Status { get; set; }
}

public class PointCurrentValue
{
    public int PointId { get; set; }
    public int UnitId { get; set; }
    public double Value { get; set; }
    public DateTime Timestamp { get; set; }
    public PointStatus Status { get; set; }
    public double DeviationPercent { get; set; }
}
