namespace PumpedStorageMonitoring.Models;

public enum BlackStartReadiness
{
    NotReady = 0,
    PartiallyReady = 1,
    Ready = 2
}

public enum ComponentStatus
{
    Normal = 0,
    Warning = 1,
    Fault = 2
}

public enum BatteryHealthLevel
{
    New = 0,
    Good = 1,
    Degraded = 2,
    Aged = 3,
    EndOfLife = 4
}

public class BatteryHealthStatus
{
    public double InternalResistance { get; set; }
    public double BaseCapacityAh { get; set; }
    public double CorrectedCapacityAh { get; set; }
    public double TemperatureC { get; set; }
    public double StateOfCharge { get; set; }
    public BatteryHealthLevel HealthLevel { get; set; }
    public double HealthScore { get; set; }
    public double AgingFactor { get; set; }
    public double TemperatureCorrectionFactor { get; set; }
    public string Diagnosis { get; set; } = string.Empty;
}

public class BlackStartSettings
{
    public double DcSystemMinVoltage { get; set; } = 220.0;
    public double DcSystemMinCapacityAh { get; set; } = 100.0;
    public double GovernorMinPressure { get; set; } = 15.0;
    public double BallValveMinVoltage { get; set; } = 380.0;
    public double LubricationMinPressure { get; set; } = 0.2;
    public double CoolingWaterMinPressure { get; set; } = 0.15;
    public double BrakeSystemMinPressure { get; set; } = 0.6;
    public double EstimatedStartupTimeMinutes { get; set; } = 15.0;
    public double EstimatedGridConnectionTimeMinutes { get; set; } = 25.0;
    public double EstimatedFullLoadTimeMinutes { get; set; } = 45.0;

    public double BatteryNominalResistanceMohm { get; set; } = 5.0;
    public double BatteryNominalCapacityAh { get; set; } = 200.0;
    public double BatteryResistanceWarningThreshold { get; set; } = 8.0;
    public double BatteryResistanceFaultThreshold { get; set; } = 12.0;
    public double BatteryMinTemperatureC { get; set; } = -10.0;
    public double BatteryMaxTemperatureC { get; set; } = 45.0;
    public double BatteryOptimalTemperatureC { get; set; } = 25.0;
    public int DcVoltagePointId { get; set; } = 70;
    public int DcCapacityPointId { get; set; } = 72;
    public int DcDischargeCurrentPointId { get; set; } = 84;
    public int BatteryTempPointId { get; set; } = 85;
    public double DischargePulseAmperage { get; set; } = 50.0;
}

public class BlackStartComponentStatus
{
    public string ComponentName { get; set; } = string.Empty;
    public ComponentStatus Status { get; set; }
    public double CurrentValue { get; set; }
    public double Threshold { get; set; }
    public string Unit { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class BlackStartAssessmentResult
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public DateTime AssessmentTime { get; set; }

    public BlackStartReadiness OverallReadiness { get; set; }
    public double ReadinessScore { get; set; }

    public List<BlackStartComponentStatus> Components { get; set; } = new();

    public double DcSystemVoltage { get; set; }
    public double DcSystemCapacity { get; set; }
    public double GovernorOilPressure { get; set; }
    public double BallValvePowerVoltage { get; set; }
    public double LubricationPressure { get; set; }
    public double CoolingWaterPressure { get; set; }
    public double BrakePressure { get; set; }

    public BatteryHealthStatus BatteryHealth { get; set; } = new();
    public double OriginalCapacityEstimate { get; set; }
    public double ResistanceCorrectedCapacity { get; set; }
    public double TemperatureCorrectedCapacity { get; set; }

    public bool DcSystemOk { get; set; }
    public bool GovernorOk { get; set; }
    public bool BallValvePowerOk { get; set; }
    public bool LubricationOk { get; set; }
    public bool CoolingOk { get; set; }
    public bool BrakeOk { get; set; }
    public bool AuxiliarySystemsOk { get; set; }

    public double EstimatedStartupTime { get; set; }
    public double EstimatedGridConnectionTime { get; set; }
    public double EstimatedFullLoadTime { get; set; }

    public string AssessmentNotes { get; set; } = string.Empty;
    public string RecommendedActions { get; set; } = string.Empty;
}

public class UnitBlackStartStatus
{
    public int UnitId { get; set; }
    public string UnitName { get; set; } = string.Empty;
    public BlackStartReadiness Readiness { get; set; }
    public double ReadinessScore { get; set; }
    public bool IsBlackStartCapable { get; set; }
    public string StatusLightColor { get; set; } = string.Empty;
}

public class BlackStartSimulationRequest
{
    public int UnitId { get; set; }
    public bool SimulateGridFailure { get; set; } = true;
    public bool SimulateDcSystemDegradation { get; set; } = false;
    public bool SimulateGovernorPressureLoss { get; set; } = false;
}
