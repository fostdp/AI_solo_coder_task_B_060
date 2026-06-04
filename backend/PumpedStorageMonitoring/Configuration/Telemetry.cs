using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PumpedStorageMonitoring.Configuration;

public static class Telemetry
{
    public const string ServiceName = "pumped-storage-monitor";

    public static readonly ActivitySource ModbusPollerActivitySource =
        new("PumpedStorageMonitoring.ModbusPoller", "1.0.0");

    public static readonly ActivitySource TransientAnalyzerActivitySource =
        new("PumpedStorageMonitoring.TransientAnalyzer", "1.0.0");

    public static readonly ActivitySource AlarmPublisherActivitySource =
        new("PumpedStorageMonitoring.AlarmPublisher", "1.0.0");

    public static readonly ActivitySource DataPersistenceActivitySource =
        new("PumpedStorageMonitoring.DataPersistence", "1.0.0");

    public static readonly ActivitySource CavitationMonitorActivitySource =
        new("PumpedStorageMonitoring.CavitationMonitor", "1.0.0");

    public static readonly ActivitySource TorsionalMonitorActivitySource =
        new("PumpedStorageMonitoring.TorsionalMonitor", "1.0.0");

    public static readonly ActivitySource SynergisticControlActivitySource =
        new("PumpedStorageMonitoring.SynergisticControl", "1.0.0");

    public static readonly ActivitySource BlackStartAssessmentActivitySource =
        new("PumpedStorageMonitoring.BlackStartAssessment", "1.0.0");

    public static readonly Meter Meter = new("PumpedStorageMonitoring.Metrics", "1.0.0");

    public static readonly Counter<long> ModbusReadTotal = Meter.CreateCounter<long>(
        "modbus.read.total", "次", "Modbus读取总次数");

    public static readonly Counter<long> ModbusReadErrors = Meter.CreateCounter<long>(
        "modbus.read.errors", "次", "Modbus读取错误次数");

    public static readonly Histogram<double> ModbusReadDuration = Meter.CreateHistogram<double>(
        "modbus.read.duration", "ms", "Modbus单次读取耗时");

    public static readonly Counter<long> TransitionsDetected = Meter.CreateCounter<long>(
        "transient.detected", "次", "过渡过程检测次数");

    public static readonly Counter<long> FftCalculations = Meter.CreateCounter<long>(
        "fft.calculations", "次", "FFT计算次数");

    public static readonly Histogram<double> FftCalculationDuration = Meter.CreateHistogram<double>(
        "fft.calculation.duration", "ms", "FFT计算耗时");

    public static readonly Counter<long> AlarmsTriggered = Meter.CreateCounter<long>(
        "alarm.triggered", "次", "告警触发次数",
        new[] { new KeyValuePair<string, object?>("level", "all") });

    public static readonly Counter<long> MqttPublished = Meter.CreateCounter<long>(
        "mqtt.published", "次", "MQTT消息发布次数");

    public static readonly Counter<long> MqttPublishErrors = Meter.CreateCounter<long>(
        "mqtt.publish.errors", "次", "MQTT发布失败次数");

    public static readonly Counter<long> DataPointsWritten = Meter.CreateCounter<long>(
        "db.points.written", "条", "数据库写入测点数据条数");

    public static readonly Histogram<double> DbWriteDuration = Meter.CreateHistogram<double>(
        "db.write.duration", "ms", "数据库批量写入耗时");

    public static readonly Counter<long> ChannelItemsWritten = Meter.CreateCounter<long>(
        "channel.items.written", "条", "Channel写入条数");

    public static readonly Counter<long> CavitationAnalyses = Meter.CreateCounter<long>(
        "cavitation.analyses", "次", "空化监测分析次数",
        new[] { new KeyValuePair<string, object?>("level", "none") });

    public static readonly Counter<long> TorsionalAnalyses = Meter.CreateCounter<long>(
        "torsional.analyses", "次", "扭振监测分析次数",
        new[] { new KeyValuePair<string, object?>("status", "normal") });

    public static readonly Counter<long> SynergisticOptimizations = Meter.CreateCounter<long>(
        "synergistic.optimizations", "次", "协同控制优化次数");

    public static readonly Counter<long> BlackStartAssessments = Meter.CreateCounter<long>(
        "blackstart.assessments", "次", "黑启动评估次数",
        new[] { new KeyValuePair<string, object?>("readiness", "notready") });

    public static readonly Histogram<double> OptimizationDuration = Meter.CreateHistogram<double>(
        "optimization.duration", "ms", "优化算法执行耗时");

    public static readonly Histogram<double> DemodulationDuration = Meter.CreateHistogram<double>(
        "demodulation.duration", "ms", "解调分析耗时");

    public static readonly Gauge<double> CavitationIntensity = Meter.CreateGauge<double>(
        "cavitation.intensity", "MPa", "空化强度");

    public static readonly Gauge<double> TorsionalAmplitude = Meter.CreateGauge<double>(
        "torsional.amplitude", "N·m", "扭振幅值");

    public static readonly Gauge<double> BlackStartReadiness = Meter.CreateGauge<double>(
        "blackstart.readiness", "%", "黑启动就绪度");
}
