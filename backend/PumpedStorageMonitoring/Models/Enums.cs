namespace PumpedStorageMonitoring.Models;

public enum UnitOperatingCondition
{
    Stopped = 0,
    Turbine = 1,
    Pump = 2,
    PhaseModulation = 3
}

public enum AlarmLevel
{
    Level1 = 1,
    Level2 = 2,
    Level3 = 3
}

public enum MeasurementPointType
{
    SpiralCasePressure,
    DraftTubePressure,
    RotationalSpeed,
    GuideVaneOpening,
    BallValveStatus,
    Vibration,
    Temperature,
    Other
}

public enum PointStatus
{
    Normal,
    Warning,
    Alarm
}
