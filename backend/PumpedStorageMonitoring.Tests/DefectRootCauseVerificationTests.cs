using Xunit;
using PumpedStorageMonitoring.Services;
using PumpedStorageMonitoring.Models;
using Microsoft.Extensions.Options;
using Moq;
using Microsoft.Extensions.Logging;
using PumpedStorageMonitoring.Data;
using System.Reflection;

namespace PumpedStorageMonitoring.Tests;

public class DefectRootCauseVerificationTests
{
    private static readonly DateTime TestTime = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    #region 缺陷1：空化监测 - 低负荷涡带干扰误报
    [Fact(DisplayName = "根因验证_空化监测_低负荷涡带干扰不应误报为空化")]
    public void CavitationMonitoring_LowLoadVortexInterference_ShouldNotFalsePositive()
    {
        var logger = new Mock<ILogger<CavitationMonitoringService>>();
        var settings = Options.Create(new CavitationSettings
        {
            SamplingRate = 1000,
            LowLoadThresholdPct = 0.3,
            MidLoadThresholdPct = 0.7,
            VortexRopeFreqMinHz = 0.5,
            VortexRopeFreqMaxHz = 5.0,
            CavitationVortexRatioThreshold = 2.0,
            LowLoadFreqBoostFactor = 2.0,
            GuideVaneOpeningPointId = 20,
            PowerPointId = 10,
            RatedPowerMw = 300.0
        });

        var service = new CavitationMonitoringService(settings, logger.Object);

        var vortexFreq = 2.5;
        var sampleRate = settings.Value.SamplingRate;
        var duration = 2.0;
        var n = (int)(sampleRate * duration);
        var timestamps = new DateTime[n];
        var draftTubeValues = new double[n];
        var spiralCaseValues = new double[n];

        for (int i = 0; i < n; i++)
        {
            var t = i / sampleRate;
            timestamps[i] = TestTime.AddSeconds(t);
            var vortexSignal = 50.0 * Math.Sin(2 * Math.PI * vortexFreq * t);
            var vortexHarmonic = 25.0 * Math.Sin(2 * Math.PI * vortexFreq * 2 * t);
            var noise = 5.0 * Math.Sin(2 * Math.PI * 50 * t);
            draftTubeValues[i] = vortexSignal + vortexHarmonic + noise;
            spiralCaseValues[i] = 10.0 * Math.Sin(2 * Math.PI * vortexFreq * t) + 2.0;
        }

        for (int i = 0; i < n; i++)
        {
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 1,
                Value = draftTubeValues[i],
                Timestamp = timestamps[i]
            });
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 3,
                Value = spiralCaseValues[i],
                Timestamp = timestamps[i]
            });
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 20,
                Value = 15.0,
                Timestamp = timestamps[i]
            });
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 10,
                Value = 60.0,
                Timestamp = timestamps[i]
            });
        }

        var result = service.AnalyzeCavitation(1);

        Assert.NotNull(result);
        Assert.Equal(OperatingZone.LowLoad, result.OperatingZone);
        Assert.Equal(VortexPattern.VortexRope, result.DetectedPattern);
        Assert.True(result.VortexRopeFreq > 0, $"应检测到涡带频率，实际{result.VortexRopeFreq}");
        Assert.True(result.AdaptiveBandStartHz > settings.Value.HighFreqBandStartHz,
            $"低负荷时检测频带上移，起始{result.AdaptiveBandStartHz} > {settings.Value.HighFreqBandStartHz}");

        var cavitationVortexRatio = result.CavitationToVortexRatio;
        Assert.True(cavitationVortexRatio < settings.Value.CavitationVortexRatioThreshold,
            $"空化/涡带比率{result.CavitationToVortexRatio:F2} < 阈值{settings.Value.CavitationVortexRatioThreshold}，不应误报");

        Assert.True(result.CavitationIntensity < settings.Value.CavitationWarningThreshold,
            $"纯涡带场景下空化强度{result.CavitationIntensity:F2}应低于预警阈值");
    }

    [Fact(DisplayName = "根因验证_空化监测_真空中化在低负荷下仍能正确检测")]
    public void CavitationMonitoring_TrueCavitationAtLowLoad_ShouldStillDetect()
    {
        var logger = new Mock<ILogger<CavitationMonitoringService>>();
        var settings = Options.Create(new CavitationSettings
        {
            SamplingRate = 2000,
            LowLoadThresholdPct = 0.3,
            MidLoadThresholdPct = 0.7,
            VortexRopeFreqMinHz = 0.5,
            VortexRopeFreqMaxHz = 5.0,
            CavitationVortexRatioThreshold = 2.0,
            LowLoadFreqBoostFactor = 2.0,
            GuideVaneOpeningPointId = 20,
            PowerPointId = 10,
            RatedPowerMw = 300.0
        });

        var service = new CavitationMonitoringService(settings, logger.Object);

        var vortexFreq = 2.0;
        var cavitationFreq = 150.0;
        var sampleRate = settings.Value.SamplingRate;
        var duration = 2.0;
        var n = (int)(sampleRate * duration);
        var timestamps = new DateTime[n];
        var draftTubeValues = new double[n];
        var spiralCaseValues = new double[n];

        for (int i = 0; i < n; i++)
        {
            var t = i / sampleRate;
            timestamps[i] = TestTime.AddSeconds(t);
            var vortexSignal = 30.0 * Math.Sin(2 * Math.PI * vortexFreq * t);
            var cavitationSignal = 80.0 * Math.Sin(2 * Math.PI * cavitationFreq * t) *
                                   (1 + 0.5 * Math.Sin(2 * Math.PI * vortexFreq * t));
            draftTubeValues[i] = vortexSignal + cavitationSignal;
            spiralCaseValues[i] = 20.0 * Math.Sin(2 * Math.PI * vortexFreq * t) + 5.0;
        }

        for (int i = 0; i < n; i++)
        {
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 1,
                Value = draftTubeValues[i],
                Timestamp = timestamps[i]
            });
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 3,
                Value = spiralCaseValues[i],
                Timestamp = timestamps[i]
            });
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 20,
                Value = 20.0,
                Timestamp = timestamps[i]
            });
            service.AddPressureData(1, new MeasurementData
            {
                UnitId = 1,
                PointId = 10,
                Value = 80.0,
                Timestamp = timestamps[i]
            });
        }

        var result = service.AnalyzeCavitation(1);

        Assert.NotNull(result);
        Assert.Equal(OperatingZone.LowLoad, result.OperatingZone);
        Assert.Equal(VortexPattern.Mixed, result.DetectedPattern);
        Assert.True(result.CavitationToVortexRatio >= settings.Value.CavitationVortexRatioThreshold,
            $"混合模式下空化/涡带比率{result.CavitationToVortexRatio:F2}应 >= 阈值{settings.Value.CavitationVortexRatioThreshold}");
    }
    #endregion

    #region 缺陷2：协同控制 - 球阀卡涩曲线无法执行
    [Fact(DisplayName = "根因验证_协同控制_球阀卡涩时应动态调整曲线")]
    public void SynergisticControl_BallValveJammed_ShouldDynamicallyAdjustCurve()
    {
        var dbContext = new Mock<DatabaseContext>();
        var logger = new Mock<ILogger<SynergisticControlService>>();
        var settings = Options.Create(new SynergisticControlSettings
        {
            PopulationSize = 20,
            MaxIterations = 50,
            SlowResponseThreshold = 1.3,
            JammedThreshold = 2.0,
            MaxAllowableDurationRatio = 3.0,
            ExecutabilityThreshold = 0.6
        });

        var service = new SynergisticControlService(dbContext.Object, settings, logger.Object);

        var baseTime = TestTime;
        var historyData = new List<HistoricalTransitionData>();
        for (int i = 0; i < 5; i++)
        {
            historyData.Add(new HistoricalTransitionData
            {
                Id = i + 1,
                UnitId = 1,
                TransitionType = "StartUp",
                Head = 300,
                BallValveDuration = 25.0 + i * 0.5,
                GuideVaneDuration = 15.0,
                BallValveStartDelay = 0,
                GuideVaneStartDelay = 2.0,
                PressureRise = 5.0,
                SpeedRise = 8.0,
                TransitionTime = baseTime.AddDays(-i)
            });
        }

        var jammedTime = baseTime.AddDays(-6);
        historyData.Add(new HistoricalTransitionData
        {
            Id = 0,
            UnitId = 1,
            TransitionType = "StartUp",
            Head = 300,
            BallValveDuration = 28.0,
            GuideVaneDuration = 15.0,
            BallValveStartDelay = 0,
            GuideVaneStartDelay = 2.0,
            PressureRise = 5.0,
            SpeedRise = 8.0,
            TransitionTime = jammedTime
        });

        var statusData = new List<MeasurementData>
        {
            new() { UnitId = 1, PointId = 55, Value = 28.0, Timestamp = jammedTime },
            new() { UnitId = 1, PointId = 56, Value = 15.0, Timestamp = jammedTime },
            new() { UnitId = 1, PointId = 57, Value = 35.0, Timestamp = jammedTime },
            new() { UnitId = 1, PointId = 58, Value = 20.0, Timestamp = jammedTime }
        };

        service.AddHistoricalData(1, historyData);
        service.AddEquipmentStatusData(1, statusData);

        var result = service.OptimizeSynergisticControl(1, TransitionType.StartUp, 300);

        Assert.NotNull(result);
        Assert.NotNull(result.BallValveHealth);
        Assert.True(result.BallValveHealth.Status == EquipmentHealthStatus.Jammed ||
                    result.BallValveHealth.Status == EquipmentHealthStatus.SlowResponse,
            $"球阀状态应为卡涩或迟缓，实际{result.BallValveHealth.Status}");

        Assert.True(result.Feasibility != CurveFeasibility.FullyExecutable,
            $"检测到卡涩后曲线不应标记为完全可执行，实际{result.Feasibility}");

        Assert.True(result.WasAdjusted, "检测到卡涩后曲线应被调整");
        Assert.NotNull(result.AdjustedSequence, "应返回调整后的时序");
        Assert.True(result.AdjustedSequence.BallValveDuration > 10,
            $"调整后球阀时间应延长，实际{result.AdjustedSequence.BallValveDuration}");

        Assert.True(result.DynamicPressureRise <= result.OptimalSequence.PressureRise * 1.2,
            $"调整后压力上升应保持在合理范围");
        Assert.NotNull(result.AdjustmentReason);
    }

    [Fact(DisplayName = "根因验证_协同控制_球阀故障时应标记不可执行")]
    public void SynergisticControl_BallValveFailed_ShouldMarkNotExecutable()
    {
        var dbContext = new Mock<DatabaseContext>();
        var logger = new Mock<ILogger<SynergisticControlService>>();
        var settings = Options.Create(new SynergisticControlSettings
        {
            PopulationSize = 10,
            MaxIterations = 20,
            SlowResponseThreshold = 1.3,
            JammedThreshold = 2.0,
            MaxAllowableDurationRatio = 3.0,
            ExecutabilityThreshold = 0.6
        });

        var service = new SynergisticControlService(dbContext.Object, settings, logger.Object);

        var failedTime = TestTime.AddDays(-1);
        var historyData = new List<HistoricalTransitionData>
        {
            new()
            {
                Id = 1,
                UnitId = 1,
                TransitionType = "StartUp",
                Head = 300,
                BallValveDuration = 40.0,
                GuideVaneDuration = 15.0,
                BallValveStartDelay = 0,
                GuideVaneStartDelay = 2.0,
                PressureRise = 8.0,
                SpeedRise = 12.0,
                TransitionTime = failedTime
            }
        };

        var statusData = new List<MeasurementData>
        {
            new() { UnitId = 1, PointId = 55, Value = 40.0, Timestamp = failedTime },
            new() { UnitId = 1, PointId = 56, Value = 15.0, Timestamp = failedTime },
            new() { UnitId = 1, PointId = 57, Value = 0, Timestamp = failedTime },
            new() { UnitId = 1, PointId = 58, Value = 0, Timestamp = failedTime }
        };

        service.AddHistoricalData(1, historyData);
        service.AddEquipmentStatusData(1, statusData);

        var result = service.OptimizeSynergisticControl(1, TransitionType.StartUp, 300);

        Assert.NotNull(result);
        Assert.True(result.Feasibility == CurveFeasibility.NotExecutable ||
                    result.Feasibility == CurveFeasibility.ConditionallyExecutable,
            $"设备故障时应标记为不可执行或有条件执行，实际{result.Feasibility}");
        Assert.NotNull(result.AdjustmentReason);
    }
    #endregion

    #region 缺陷3：扭振监测 - 电气功率波动误判为扭振
    [Fact(DisplayName = "根因验证_扭振监测_纯电气功率波动不应误判为轴系扭振")]
    public void TorsionalVibration_PurelyElectricalOscillation_ShouldNotMisdiagnose()
    {
        var logger = new Mock<ILogger<TorsionalVibrationService>>();
        var settings = Options.Create(new TorsionalVibrationSettings
        {
            SamplingRate = 1000,
            ElectricalCoherenceThreshold = 0.85,
            PhaseDiffThreshold = 15.0,
            PfVariationThreshold = 0.02,
            ElectricalAttenuationFactor = 0.1,
            MixedAttenuationFactor = 0.5
        });

        var service = new TorsionalVibrationService(settings, logger.Object);

        var electricalFreq = 2.0;
        var sampleRate = settings.Value.SamplingRate;
        var duration = 5.0;
        var n = (int)(sampleRate * duration);
        var timestamps = new DateTime[n];
        var speedValues = new double[n];
        var powerValues = new double[n];
        var voltageValues = new double[n];
        var currentValues = new double[n];
        var pfValues = new double[n];

        for (int i = 0; i < n; i++)
        {
            var t = i / sampleRate;
            timestamps[i] = TestTime.AddSeconds(t);
            var oscillation = 5.0 * Math.Sin(2 * Math.PI * electricalFreq * t);
            speedValues[i] = 3000.0 + 0.5 * oscillation;
            powerValues[i] = 200.0 + 20.0 * oscillation;
            voltageValues[i] = 13800.0 + 500.0 * Math.Sin(2 * Math.PI * electricalFreq * t);
            currentValues[i] = 8000.0 + 300.0 * Math.Sin(2 * Math.PI * electricalFreq * t);
            pfValues[i] = 0.85 + 0.03 * Math.Sin(2 * Math.PI * electricalFreq * t);
        }

        for (int i = 0; i < n; i++)
        {
            service.AddMeasurementData(1, new List<MeasurementData>
            {
                new() { UnitId = 1, PointId = 40, Value = speedValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 42, Value = powerValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 45, Value = voltageValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 46, Value = currentValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 47, Value = pfValues[i], Timestamp = timestamps[i] }
            });
        }

        var result = service.AnalyzeTorsionalVibration(1);

        Assert.NotNull(result);
        Assert.True(result.OscillationSource == OscillationSource.PurelyElectrical ||
                    result.OscillationSource == OscillationSource.Mixed,
            $"功率因数突变应判定为纯电气或混合振荡，实际{result.OscillationSource}");

        Assert.True(result.PowerFactorVariation > 0.01,
            $"应检测到功率因数波动，实际{result.PowerFactorVariation:F3}");

        Assert.True(result.CorrectedOscillationAmp < result.OriginalOscillationAmp * 0.6,
            $"电气振荡修正后振幅应大幅衰减，原值{result.OriginalOscillationAmp:F2}，修正后{result.CorrectedOscillationAmp:F2}");

        if (result.OscillationSource == OscillationSource.PurelyElectrical)
        {
            Assert.True(result.MechanicalComponentRatio < 0.3,
                $"纯电气振荡机械分量应<30%，实际{result.MechanicalComponentRatio:F2}");
        }
    }

    [Fact(DisplayName = "根因验证_扭振监测_真扭振仍能正确检测")]
    public void TorsionalVibration_TrueMechanicalTorsion_ShouldStillDetect()
    {
        var logger = new Mock<ILogger<TorsionalVibrationService>>();
        var settings = Options.Create(new TorsionalVibrationSettings
        {
            SamplingRate = 1000,
            ElectricalCoherenceThreshold = 0.85,
            PhaseDiffThreshold = 15.0,
            PfVariationThreshold = 0.02,
            ElectricalAttenuationFactor = 0.1,
            MixedAttenuationFactor = 0.5
        });

        var service = new TorsionalVibrationService(settings, logger.Object);

        var torsionFreq = 15.0;
        var sampleRate = settings.Value.SamplingRate;
        var duration = 5.0;
        var n = (int)(sampleRate * duration);
        var timestamps = new DateTime[n];
        var speedValues = new double[n];
        var powerValues = new double[n];
        var voltageValues = new double[n];
        var currentValues = new double[n];
        var pfValues = new double[n];

        for (int i = 0; i < n; i++)
        {
            var t = i / sampleRate;
            timestamps[i] = TestTime.AddSeconds(t);
            var torsionSignal = 20.0 * Math.Sin(2 * Math.PI * torsionFreq * t);
            speedValues[i] = 3000.0 + torsionSignal;
            powerValues[i] = 200.0 + 15.0 * Math.Sin(2 * Math.PI * torsionFreq * t - Math.PI / 4);
            voltageValues[i] = 13800.0;
            currentValues[i] = 8000.0;
            pfValues[i] = 0.90;
        }

        for (int i = 0; i < n; i++)
        {
            service.AddMeasurementData(1, new List<MeasurementData>
            {
                new() { UnitId = 1, PointId = 40, Value = speedValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 42, Value = powerValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 45, Value = voltageValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 46, Value = currentValues[i], Timestamp = timestamps[i] },
                new() { UnitId = 1, PointId = 47, Value = pfValues[i], Timestamp = timestamps[i] }
            });
        }

        var result = service.AnalyzeTorsionalVibration(1);

        Assert.NotNull(result);
        Assert.True(result.OscillationSource == OscillationSource.PurelyMechanical ||
                    result.OscillationSource == OscillationSource.Mixed,
            $"纯扭振应判定为机械或混合振荡，实际{result.OscillationSource}");

        Assert.True(result.ElectricalCoherence < settings.Value.ElectricalCoherenceThreshold ||
                    Math.Abs(result.SpeedPowerPhaseDiff) < settings.Value.PhaseDiffThreshold,
            $"扭振应满足相干性<{settings.Value.ElectricalCoherenceThreshold}或相位差<{settings.Value.PhaseDiffThreshold}°");

        Assert.True(Math.Abs(result.CorrectedOscillationAmp - result.OriginalOscillationAmp) < result.OriginalOscillationAmp * 0.5,
            $"纯机械扭振修正后振幅不应大幅衰减，原值{result.OriginalOscillationAmp:F2}，修正后{result.CorrectedOscillationAmp:F2}");
    }
    #endregion

    #region 缺陷4：黑启动评估 - 蓄电池老化容量估算偏差
    [Fact(DisplayName = "根因验证_黑启动评估_老化蓄电池容量应被修正降低")]
    public void BlackStartAssessment_AgedBattery_ShouldCorrectCapacityDownward()
    {
        var dbContext = new Mock<DatabaseContext>();
        var logger = new Mock<ILogger<BlackStartAssessmentService>>();
        var settings = Options.Create(new BlackStartSettings
        {
            DcSystemMinVoltage = 220.0,
            DcSystemMinCapacityAh = 100.0,
            GovernorMinPressure = 15.0,
            BallValveMinVoltage = 380.0,
            LubricationMinPressure = 0.2,
            CoolingWaterMinPressure = 0.15,
            BrakeSystemMinPressure = 0.6,
            BatteryNominalResistanceMohm = 5.0,
            BatteryNominalCapacityAh = 200.0,
            BatteryResistanceWarningThreshold = 8.0,
            BatteryResistanceFaultThreshold = 12.0,
            BatteryOptimalTemperatureC = 25.0,
            DcVoltagePointId = 70,
            DcCapacityPointId = 72,
            DcDischargeCurrentPointId = 84,
            BatteryTempPointId = 85,
            DischargePulseAmperage = 50.0
        });

        var service = new BlackStartAssessmentService(dbContext.Object, settings, logger.Object);

        var baseTime = TestTime;
        var dataPoints = new List<MeasurementData>();

        for (int i = 0; i < 20; i++)
        {
            var t = baseTime.AddSeconds(i * 0.5);
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 70, Value = 235.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 72, Value = 150.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 74, Value = 18.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 76, Value = 400.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 78, Value = 0.25, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 80, Value = 0.2, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 82, Value = 0.8, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 84, Value = i < 5 ? 0 : 55.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 85, Value = 25.0, Timestamp = t });
        }

        service.AddMeasurementData(1, dataPoints);

        var result = service.AssessBlackStartCapability(1).Result;

        Assert.NotNull(result);
        Assert.NotNull(result.BatteryHealth);

        Assert.True(result.BatteryHealth.InternalResistance > settings.Value.BatteryNominalResistanceMohm,
            $"检测到放电脉冲后内阻应>标称值{settings.Value.BatteryNominalResistanceMohm}mΩ，实际{result.BatteryHealth.InternalResistance:F1}mΩ");

        Assert.True(result.ResistanceCorrectedCapacity < result.OriginalCapacityEstimate,
            $"老化电池修正后容量{result.ResistanceCorrectedCapacity:F1}Ah应<原始估算{result.OriginalCapacityEstimate:F1}Ah");

        Assert.True(result.BatteryHealth.AgingFactor < 1.0,
            $"老化电池老化系数应<1.0，实际{result.BatteryHealth.AgingFactor:F2}");

        Assert.True(result.BatteryHealth.HealthLevel >= BatteryHealthLevel.Degraded,
            $"老化电池健康等级应>=Degraded，实际{result.BatteryHealth.HealthLevel}");

        if (result.ResistanceCorrectedCapacity < settings.Value.DcSystemMinCapacityAh)
        {
            Assert.False(result.DcSystemOk,
                $"修正后容量{result.ResistanceCorrectedCapacity:F1}Ah<阈值{settings.Value.DcSystemMinCapacityAh}Ah，直流系统应标记为故障");
        }
    }

    [Fact(DisplayName = "根因验证_黑启动评估_低温环境下容量应被温度修正降低")]
    public void BlackStartAssessment_LowTemperature_ShouldApplyTemperatureCorrection()
    {
        var dbContext = new Mock<DatabaseContext>();
        var logger = new Mock<ILogger<BlackStartAssessmentService>>();
        var settings = Options.Create(new BlackStartSettings
        {
            DcSystemMinVoltage = 220.0,
            DcSystemMinCapacityAh = 100.0,
            GovernorMinPressure = 15.0,
            BallValveMinVoltage = 380.0,
            LubricationMinPressure = 0.2,
            CoolingWaterMinPressure = 0.15,
            BrakeSystemMinPressure = 0.6,
            BatteryNominalResistanceMohm = 5.0,
            BatteryNominalCapacityAh = 200.0,
            BatteryResistanceWarningThreshold = 8.0,
            BatteryResistanceFaultThreshold = 12.0,
            BatteryOptimalTemperatureC = 25.0,
            DcVoltagePointId = 70,
            DcCapacityPointId = 72,
            DcDischargeCurrentPointId = 84,
            BatteryTempPointId = 85,
            DischargePulseAmperage = 50.0
        });

        var service = new BlackStartAssessmentService(dbContext.Object, settings, logger.Object);

        var baseTime = TestTime;
        var lowTemp = -10.0;
        var dataPoints = new List<MeasurementData>();

        for (int i = 0; i < 15; i++)
        {
            var t = baseTime.AddSeconds(i * 0.5);
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 70, Value = 230.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 72, Value = 120.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 74, Value = 18.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 76, Value = 400.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 78, Value = 0.25, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 80, Value = 0.2, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 82, Value = 0.8, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 84, Value = 10.0, Timestamp = t });
            dataPoints.Add(new MeasurementData { UnitId = 1, PointId = 85, Value = lowTemp, Timestamp = t });
        }

        service.AddMeasurementData(1, dataPoints);

        var result = service.AssessBlackStartCapability(1).Result;

        Assert.NotNull(result);
        Assert.True(result.BatteryHealth.TemperatureCorrectionFactor < 1.0,
            $"低温{lowTemp}°C下温度修正系数应<1.0，实际{result.BatteryHealth.TemperatureCorrectionFactor:F3}");

        Assert.True(result.TemperatureCorrectedCapacity < result.ResistanceCorrectedCapacity,
            $"低温修正后容量{result.TemperatureCorrectedCapacity:F1}Ah应<内阻修正后{result.ResistanceCorrectedCapacity:F1}Ah");
    }
    #endregion

    #region 私有方法测试辅助
    private static object? InvokePrivateMethod(object target, string methodName, params object[] parameters)
    {
        var method = target.GetType().GetMethod(methodName,
            BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
        return method?.Invoke(target, parameters);
    }
    #endregion
}
