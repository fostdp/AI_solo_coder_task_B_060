using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Core.Models;
using BlackStartEvaluator.Models;

namespace BlackStartEvaluator;

public interface IBlackStartEvaluator
{
    void AddMeasurementData(int unitId, IEnumerable<MeasurementData> data);
    BlackStartAssessmentResult Assess(int unitId, BlackStartSimulationRequest? simulation = null);
    BlackStartAssessmentResult? GetLastResult(int unitId);
}

public class BlackStartEvaluatorService : IBlackStartEvaluator
{
    private readonly IOptions<BlackStartSettings> _settings;
    private readonly ILogger<BlackStartEvaluatorService> _logger;
    private readonly Dictionary<int, List<MeasurementData>> _measurementBuffers = new();
    private readonly Dictionary<int, BlackStartAssessmentResult> _lastResults = new();
    private readonly object _lock = new();

    public BlackStartEvaluatorService(
        IOptions<BlackStartSettings> settings,
        ILogger<BlackStartEvaluatorService> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public void AddMeasurementData(int unitId, IEnumerable<MeasurementData> data)
    {
        var relevantData = data.Where(d =>
            IsRelevantPoint(d.PointId) && d.UnitId == unitId).ToList();

        if (relevantData.Count == 0) return;

        lock (_lock)
        {
            if (!_measurementBuffers.ContainsKey(unitId))
                _measurementBuffers[unitId] = new List<MeasurementData>();

            _measurementBuffers[unitId].AddRange(relevantData);

            var maxAge = TimeSpan.FromMinutes(10);
            var cutoffTime = DateTime.UtcNow - maxAge;
            _measurementBuffers[unitId] = _measurementBuffers[unitId]
                .Where(d => d.Timestamp >= cutoffTime).ToList();
        }
    }

    public BlackStartAssessmentResult Assess(int unitId, BlackStartSimulationRequest? simulation = null)
    {
        var settings = _settings.Value;

        List<MeasurementData> bufferData;
        lock (_lock)
        {
            bufferData = _measurementBuffers.TryGetValue(unitId, out var buffer)
                ? new List<MeasurementData>(buffer) : new();
        }

        var windowStart = DateTime.UtcNow.AddMinutes(-5);
        var recentData = bufferData.Where(d => d.Timestamp >= windowStart).ToList();

        var dcVoltage = GetAverageValue(recentData, settings.DcVoltagePointId, settings.DcVoltagePointId + 1);
        var baseCapacity = GetAverageValue(recentData, settings.DcCapacityPointId, settings.DcCapacityPointId + 1);
        var governorPressure = GetAverageValue(recentData, 74, 75);
        var ballValveVoltage = GetAverageValue(recentData, 76, 77);
        var lubricationPressure = GetAverageValue(recentData, 78, 79);
        var coolingWaterPressure = GetAverageValue(recentData, 80, 81);
        var brakePressure = GetAverageValue(recentData, 82, 83);
        var dischargeCurrent = GetAverageValue(recentData, settings.DcDischargeCurrentPointId, 0);
        var batteryTemp = GetAverageValue(recentData, settings.BatteryTempPointId, 0);

        var batteryHealth = CalculateBatteryHealth(
            dcVoltage, baseCapacity, dischargeCurrent, batteryTemp, recentData, settings);

        var originalCapacity = baseCapacity;
        var resistanceCorrectedCapacity = batteryHealth.CorrectedCapacityAh;
        var temperatureCorrectedCapacity = ApplyTemperatureCorrection(
            resistanceCorrectedCapacity, batteryTemp, settings);
        var dcCapacity = Math.Max(0, temperatureCorrectedCapacity);

        if (simulation != null)
        {
            if (simulation.SimulateDcSystemDegradation)
            {
                dcVoltage *= 0.6;
                dcCapacity *= 0.5;
            }
            if (simulation.SimulateGovernorPressureLoss)
            {
                governorPressure *= 0.3;
            }
        }

        var dcSystemOk = dcVoltage >= settings.DcSystemMinVoltage &&
                         dcCapacity >= settings.DcSystemMinCapacityAh;
        var governorOk = governorPressure >= settings.GovernorMinPressure;
        var ballValvePowerOk = ballValveVoltage >= settings.BallValveMinVoltage;
        var lubricationOk = lubricationPressure >= settings.LubricationMinPressure;
        var coolingOk = coolingWaterPressure >= settings.CoolingWaterMinPressure;
        var brakeOk = brakePressure >= settings.BrakeSystemMinPressure;

        var criticalSystems = new[] { dcSystemOk, governorOk, ballValvePowerOk };
        var auxiliarySystems = new[] { lubricationOk, coolingOk, brakeOk };
        var auxiliarySystemsOk = auxiliarySystems.All(s => s);

        var components = BuildComponentStatuses(settings, dcVoltage, dcCapacity,
            governorPressure, ballValveVoltage, lubricationPressure, coolingWaterPressure, brakePressure);

        var readyComponents = criticalSystems.Count(s => s) + auxiliarySystems.Count(s => s);
        var totalComponents = criticalSystems.Length + auxiliarySystems.Length;
        var readinessScore = (double)readyComponents / totalComponents * 100;

        var overallReadiness = DetermineOverallReadiness(criticalSystems, auxiliarySystems);
        var assessmentNotes = GenerateAssessmentNotes(components, overallReadiness);
        var recommendedActions = GenerateRecommendedActions(components, overallReadiness);

        var result = new BlackStartAssessmentResult
        {
            UnitId = unitId,
            AssessmentTime = DateTime.UtcNow,
            OverallReadiness = overallReadiness,
            ReadinessScore = readinessScore,
            Components = components,
            DcSystemVoltage = dcVoltage,
            DcSystemCapacity = dcCapacity,
            GovernorOilPressure = governorPressure,
            BallValvePowerVoltage = ballValveVoltage,
            LubricationPressure = lubricationPressure,
            CoolingWaterPressure = coolingWaterPressure,
            BrakePressure = brakePressure,
            BatteryHealth = batteryHealth,
            OriginalCapacityEstimate = originalCapacity,
            ResistanceCorrectedCapacity = resistanceCorrectedCapacity,
            TemperatureCorrectedCapacity = temperatureCorrectedCapacity,
            DcSystemOk = dcSystemOk,
            GovernorOk = governorOk,
            BallValvePowerOk = ballValvePowerOk,
            LubricationOk = lubricationOk,
            CoolingOk = coolingOk,
            BrakeOk = brakeOk,
            AuxiliarySystemsOk = auxiliarySystemsOk,
            AssessmentNotes = assessmentNotes,
            RecommendedActions = recommendedActions
        };

        lock (_lock)
        {
            _lastResults[unitId] = result;
        }

        return result;
    }

    public BlackStartAssessmentResult? GetLastResult(int unitId)
    {
        lock (_lock)
        {
            return _lastResults.TryGetValue(unitId, out var result) ? result : null;
        }
    }

    private static bool IsRelevantPoint(int pointId)
    {
        return IsAuxiliarySystemPoint(pointId) || IsBatteryMonitorPoint(pointId);
    }

    private static bool IsAuxiliarySystemPoint(int pointId) => pointId is >= 70 and <= 83;
    private static bool IsBatteryMonitorPoint(int pointId) => pointId is 84 or 85;

    private static double GetAverageValue(List<MeasurementData> data, int primaryPointId, int secondaryPointId)
    {
        var relevantData = data.Where(d => d.PointId == primaryPointId || d.PointId == secondaryPointId).ToList();
        return relevantData.Count > 0 ? relevantData.Average(d => d.Value) : 0;
    }

    private static BatteryHealthStatus CalculateBatteryHealth(
        double voltage, double baseCapacity, double dischargeCurrent,
        double temperature, List<MeasurementData> recentData, BlackStartSettings settings)
    {
        var health = new BatteryHealthStatus
        {
            BaseCapacityAh = baseCapacity,
            TemperatureC = temperature > 0 ? temperature : settings.BatteryOptimalTemperatureC,
            StateOfCharge = voltage / 240.0
        };

        var internalResistance = CalculateInternalResistance(recentData, settings);
        health.InternalResistance = internalResistance;

        var agingFactor = CalculateAgingFactor(internalResistance, settings);
        health.AgingFactor = agingFactor;

        var tempCorrectionFactor = CalculateTemperatureCorrectionFactor(health.TemperatureC, settings);
        health.TemperatureCorrectionFactor = tempCorrectionFactor;

        health.CorrectedCapacityAh = baseCapacity * agingFactor;

        health.HealthScore = 100.0 * Math.Max(0, Math.Min(1.0,
            1.0 - (internalResistance - settings.BatteryNominalResistanceMohm) /
            (settings.BatteryResistanceFaultThreshold - settings.BatteryNominalResistanceMohm)));

        health.HealthLevel = AssessBatteryHealthLevel(internalResistance, settings);
        health.Diagnosis = BuildBatteryDiagnosis(health, settings);

        return health;
    }

    private static double CalculateInternalResistance(
        List<MeasurementData> recentData, BlackStartSettings settings)
    {
        if (recentData.Count < 10)
            return settings.BatteryNominalResistanceMohm;

        var voltageData = recentData
            .Where(d => d.PointId == settings.DcVoltagePointId || d.PointId == settings.DcVoltagePointId + 1)
            .OrderBy(d => d.Timestamp)
            .ToList();

        var currentData = recentData
            .Where(d => d.PointId == settings.DcDischargeCurrentPointId)
            .OrderBy(d => d.Timestamp)
            .ToList();

        if (voltageData.Count < 5 || currentData.Count < 2)
            return settings.BatteryNominalResistanceMohm;

        var pulseStart = currentData.FirstOrDefault(d => d.Value >= settings.DischargePulseAmperage * 0.8);
        if (pulseStart == null)
            return settings.BatteryNominalResistanceMohm;

        var beforePulse = voltageData
            .Where(d => d.Timestamp < pulseStart.Timestamp)
            .OrderByDescending(d => d.Timestamp)
            .Take(3)
            .Average(d => d.Value);

        var duringPulse = voltageData
            .Where(d => d.Timestamp >= pulseStart.Timestamp &&
                        d.Timestamp <= pulseStart.Timestamp.AddSeconds(2))
            .Take(5)
            .Average(d => d.Value);

        var voltageDrop = Math.Abs(beforePulse - duringPulse);
        var currentAvg = currentData
            .Where(d => d.Timestamp >= pulseStart.Timestamp &&
                        d.Timestamp <= pulseStart.Timestamp.AddSeconds(2))
            .Average(d => d.Value);

        if (currentAvg < 1.0)
            return settings.BatteryNominalResistanceMohm;

        var resistanceOhms = voltageDrop / currentAvg;
        var resistanceMohms = resistanceOhms * 1000.0;

        return Math.Max(settings.BatteryNominalResistanceMohm * 0.5,
            Math.Min(resistanceMohms, 50.0));
    }

    private static double CalculateAgingFactor(
        double internalResistanceMohm, BlackStartSettings settings)
    {
        var normalizedResistance = Math.Max(settings.BatteryNominalResistanceMohm, internalResistanceMohm);
        var ratio = normalizedResistance / settings.BatteryNominalResistanceMohm;

        if (ratio <= 1.0) return 1.0;

        var agingFactor = 1.0 - 0.15 * (ratio - 1.0);
        return Math.Max(0.3, agingFactor);
    }

    private static double CalculateTemperatureCorrectionFactor(
        double temperatureC, BlackStartSettings settings)
    {
        var deltaT = temperatureC - settings.BatteryOptimalTemperatureC;
        return deltaT >= 0
            ? 1.0 - 0.005 * deltaT
            : 1.0 + 0.008 * Math.Abs(deltaT);
    }

    private static double ApplyTemperatureCorrection(
        double capacity, double temperature, BlackStartSettings settings)
    {
        var factor = CalculateTemperatureCorrectionFactor(
            temperature > 0 ? temperature : settings.BatteryOptimalTemperatureC, settings);
        return capacity * factor;
    }

    private static BatteryHealthLevel AssessBatteryHealthLevel(
        double internalResistance, BlackStartSettings settings)
    {
        var ratio = internalResistance / settings.BatteryNominalResistanceMohm;

        if (ratio <= 1.2) return BatteryHealthLevel.New;
        if (ratio <= 1.5) return BatteryHealthLevel.Good;
        if (ratio <= 2.0) return BatteryHealthLevel.Degraded;
        if (ratio <= 2.5) return BatteryHealthLevel.Aged;
        return BatteryHealthLevel.EndOfLife;
    }

    private static string BuildBatteryDiagnosis(BatteryHealthStatus health, BlackStartSettings settings)
    {
        var parts = new List<string>
        {
            $"内阻 {health.InternalResistance:F1}mΩ (标称 {settings.BatteryNominalResistanceMohm}mΩ)"
        };

        var statusMsg = health.HealthLevel switch
        {
            BatteryHealthLevel.New => "电池状态良好",
            BatteryHealthLevel.Good => "电池状态正常",
            BatteryHealthLevel.Degraded => "电池轻度老化，容量下降",
            BatteryHealthLevel.Aged => "电池严重老化，建议维护",
            BatteryHealthLevel.EndOfLife => "电池已达寿命末期，需更换",
            _ => "状态未知"
        };
        parts.Add(statusMsg);

        if (health.AgingFactor < 0.7)
            parts.Add($"老化系数 {health.AgingFactor:F2}，容量下降明显");
        if (health.TemperatureCorrectionFactor < 0.95 || health.TemperatureCorrectionFactor > 1.05)
            parts.Add($"温度补偿系数 {health.TemperatureCorrectionFactor:F2}");

        return string.Join("；", parts);
    }

    private static List<BlackStartComponentStatus> BuildComponentStatuses(
        BlackStartSettings settings, double dcVoltage, double dcCapacity,
        double governorPressure, double ballValveVoltage, double lubricationPressure,
        double coolingWaterPressure, double brakePressure)
    {
        return new List<BlackStartComponentStatus>
        {
            new()
            {
                ComponentName = "直流系统电压",
                Status = dcVoltage >= settings.DcSystemMinVoltage ? ComponentStatus.Normal :
                         dcVoltage >= settings.DcSystemMinVoltage * 0.8 ? ComponentStatus.Warning : ComponentStatus.Fault,
                CurrentValue = dcVoltage,
                Threshold = settings.DcSystemMinVoltage,
                Unit = "V",
                Description = "机组直流控制电源电压"
            },
            new()
            {
                ComponentName = "蓄电池容量",
                Status = dcCapacity >= settings.DcSystemMinCapacityAh ? ComponentStatus.Normal :
                         dcCapacity >= settings.DcSystemMinCapacityAh * 0.7 ? ComponentStatus.Warning : ComponentStatus.Fault,
                CurrentValue = dcCapacity,
                Threshold = settings.DcSystemMinCapacityAh,
                Unit = "Ah",
                Description = "蓄电池组可用容量"
            },
            new()
            {
                ComponentName = "调速器油压",
                Status = governorPressure >= settings.GovernorMinPressure ? ComponentStatus.Normal :
                         governorPressure >= settings.GovernorMinPressure * 0.7 ? ComponentStatus.Warning : ComponentStatus.Fault,
                CurrentValue = governorPressure,
                Threshold = settings.GovernorMinPressure,
                Unit = "MPa",
                Description = "压油装置工作压力"
            },
            new()
            {
                ComponentName = "球阀操作电源",
                Status = ballValveVoltage >= settings.BallValveMinVoltage ? ComponentStatus.Normal :
                         ballValveVoltage >= settings.BallValveMinVoltage * 0.8 ? ComponentStatus.Warning : ComponentStatus.Fault,
                CurrentValue = ballValveVoltage,
                Threshold = settings.BallValveMinVoltage,
                Unit = "V",
                Description = "球阀液压系统电源"
            },
            new()
            {
                ComponentName = "润滑油压力",
                Status = lubricationPressure >= settings.LubricationMinPressure ? ComponentStatus.Normal :
                         lubricationPressure >= settings.LubricationMinPressure * 0.7 ? ComponentStatus.Warning : ComponentStatus.Fault,
                CurrentValue = lubricationPressure,
                Threshold = settings.LubricationMinPressure,
                Unit = "MPa",
                Description = "导轴承润滑油压力"
            },
            new()
            {
                ComponentName = "冷却水压力",
                Status = coolingWaterPressure >= settings.CoolingWaterMinPressure ? ComponentStatus.Normal :
                         coolingWaterPressure >= settings.CoolingWaterMinPressure * 0.7 ? ComponentStatus.Warning : ComponentStatus.Fault,
                CurrentValue = coolingWaterPressure,
                Threshold = settings.CoolingWaterMinPressure,
                Unit = "MPa",
                Description = "发电机和水轮机冷却水压力"
            },
            new()
            {
                ComponentName = "制动系统压力",
                Status = brakePressure >= settings.BrakeSystemMinPressure ? ComponentStatus.Normal :
                         brakePressure >= settings.BrakeSystemMinPressure * 0.7 ? ComponentStatus.Warning : ComponentStatus.Fault,
                CurrentValue = brakePressure,
                Threshold = settings.BrakeSystemMinPressure,
                Unit = "MPa",
                Description = "机械制动系统气压"
            }
        };
    }

    private static BlackStartReadiness DetermineOverallReadiness(bool[] criticalSystems, bool[] auxiliarySystems)
    {
        if (criticalSystems.All(s => s) && auxiliarySystems.All(s => s))
            return BlackStartReadiness.Ready;
        if (criticalSystems.All(s => s) && auxiliarySystems.Any(s => s))
            return BlackStartReadiness.PartiallyReady;
        return BlackStartReadiness.NotReady;
    }

    private static string GenerateAssessmentNotes(List<BlackStartComponentStatus> components, BlackStartReadiness readiness)
    {
        var faults = components.Where(c => c.Status == ComponentStatus.Fault).ToList();
        var warnings = components.Where(c => c.Status == ComponentStatus.Warning).ToList();

        if (readiness == BlackStartReadiness.Ready)
            return $"所有{components.Count}个子系统状态正常，机组具备黑启动能力";

        if (readiness == BlackStartReadiness.PartiallyReady)
        {
            var warningNames = string.Join("、", warnings.Select(w => w.ComponentName));
            return $"关键系统正常，但辅助系统存在{warnings.Count}项预警：{warningNames}";
        }

        var faultNames = string.Join("、", faults.Select(f => f.ComponentName));
        return $"存在{faults.Count}项故障：{faultNames}，机组当前不具备黑启动能力";
    }

    private static string GenerateRecommendedActions(List<BlackStartComponentStatus> components, BlackStartReadiness readiness)
    {
        var faults = components.Where(c => c.Status == ComponentStatus.Fault).ToList();
        var warnings = components.Where(c => c.Status == ComponentStatus.Warning).ToList();
        var actions = new List<string>();

        foreach (var fault in faults)
        {
            actions.Add($"【紧急】{fault.ComponentName}故障，请立即检查{fault.Description}");
        }

        foreach (var warning in warnings)
        {
            actions.Add($"【注意】{warning.ComponentName}偏低，建议检查{warning.Description}");
        }

        if (actions.Count == 0)
        {
            actions.Add("所有系统状态正常，可随时执行黑启动操作");
            actions.Add("建议定期进行黑启动演练");
        }

        return string.Join("；", actions);
    }
}
