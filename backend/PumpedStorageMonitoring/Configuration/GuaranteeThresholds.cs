namespace PumpedStorageMonitoring.Configuration;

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
}

public class ModbusSettings
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 502;
    public byte UnitIdentifier { get; set; } = 1;
    public int ScanIntervalMs { get; set; } = 100;
}

public class MqttSettings
{
    public string Broker { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
    public string ClientId { get; set; } = "PumpedStorageMonitor";
    public string TopicPrefix { get; set; } = "pumped_storage/alarm";
}

public class AlarmSettings
{
    public double Level1ThresholdSec { get; set; } = 1.0;
    public int Level3ThresholdMs { get; set; } = 500;
    public List<TripCondition> TripConditions { get; set; } = new();
}

public class TripCondition
{
    public int PointId { get; set; }
    public double Threshold { get; set; } = 0.15;
}

public class GuaranteeThresholds
{
    public double SpiralCasePressureRiseLimit { get; set; } = 0.30;
    public double DraftTubePressureDropLimit { get; set; } = 0.25;
    public double SpeedRiseLimit { get; set; } = 0.40;
}

public class TransientAnalysisSettings
{
    public double GuideVaneRateThreshold { get; set; } = 2.0;
    public int TransitionConfirmationCount { get; set; } = 3;
    public int PreTriggerSeconds { get; set; } = 2;
    public int PostTriggerSeconds { get; set; } = 30;
    public int AnalysisDelaySeconds { get; set; } = 10;
    public Dictionary<int, GuaranteeThresholds> UnitGuaranteeThresholds { get; set; } = new();
    public GuaranteeThresholds DefaultGuaranteeThresholds { get; set; } = new();
}
