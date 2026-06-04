using System.Threading.Channels;
using Microsoft.Extensions.Options;
using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Modules;

public class ModbusPoller : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IOptions<ModbusSettings> _modbusSettings;
    private readonly IOptions<TransientAnalysisSettings> _transientSettings;
    private readonly ILogger<ModbusPoller> _logger;
    private readonly ChannelHub _channelHub;

    private List<MeasurementPoint>? _measurementPoints;
    private Dictionary<int, UnitOperatingCondition>? _lastConditions;
    private readonly Dictionary<int, UnitTransitionState> _transitionStates = new();
    private readonly Dictionary<int, double> _lastGuideVaneOpening = new();
    private readonly Dictionary<int, double> _lastBallValveStatus = new();
    private readonly Dictionary<int, double> _lastBreakerStatus = new();
    private readonly Dictionary<int, DateTime> _lastSampleTime = new();
    private readonly Dictionary<int, int> _conditionChangeCounter = new();

    public ModbusPoller(
        IServiceProvider serviceProvider,
        IOptions<ModbusSettings> modbusSettings,
        IOptions<TransientAnalysisSettings> transientSettings,
        ILogger<ModbusPoller> logger,
        ChannelHub channelHub)
    {
        _serviceProvider = serviceProvider;
        _modbusSettings = modbusSettings;
        _transientSettings = transientSettings;
        _logger = logger;
        _channelHub = channelHub;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Modbus Poller starting");

        using var scope = _serviceProvider.CreateScope();
        var modbusService = scope.ServiceProvider.GetRequiredService<ModbusTcpService>();
        var dataStorageService = scope.ServiceProvider.GetRequiredService<DataStorageService>();

        try
        {
            await modbusService.ConnectAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect to Modbus server. Will use simulated data.");
        }

        _measurementPoints = await dataStorageService.GetAllMeasurementPoints();
        var units = await dataStorageService.GetAllUnits();
        _lastConditions = units.ToDictionary(u => u.Id, u => u.CurrentCondition);

        foreach (var unit in units)
        {
            _transitionStates[unit.Id] = new UnitTransitionState();
            _lastGuideVaneOpening[unit.Id] = 0;
            _lastBallValveStatus[unit.Id] = 0;
            _lastBreakerStatus[unit.Id] = 0;
            _lastSampleTime[unit.Id] = DateTime.UtcNow;
            _conditionChangeCounter[unit.Id] = 0;
        }

        var writer = _channelHub.MeasurementBatchChannel.Writer;
        var transitionWriter = _channelHub.TransitionDetectedChannel.Writer;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var timestamp = DateTime.UtcNow;
                var measurementData = new List<MeasurementData>();
                var readStart = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                foreach (var unitGroup in _measurementPoints.GroupBy(mp => mp.UnitId))
                {
                    var unitId = unitGroup.Key;
                    var unitPoints = unitGroup.ToList();

                    foreach (var point in unitPoints)
                    {
                        double value;
                        try
                        {
                            var rawValue = await ReadModbusValue(modbusService, point.ModbusAddress);
                            value = rawValue * point.ScalingFactor + point.Offset;
                        }
                        catch
                        {
                            value = GenerateSimulatedValue(point, timestamp, unitId);
                        }

                        var deviation = Math.Abs((value - point.SteadyStateValue) / point.SteadyStateValue);
                        var status = GetPointStatus(deviation, point.WarningThreshold, point.AlarmThreshold);

                        measurementData.Add(new MeasurementData
                        {
                            PointId = point.Id,
                            UnitId = unitId,
                            Timestamp = timestamp,
                            Value = value,
                            Status = status
                        });
                    }
                }

                var batch = new MeasurementBatch(timestamp, measurementData);
                await writer.WriteAsync(batch, stoppingToken);

                var readEnd = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Telemetry.ModbusReadTotal.Add(1);
                Telemetry.ModbusReadDuration.Record(readEnd - readStart);
                Telemetry.ChannelItemsWritten.Add(measurementData.Count);

                foreach (var unitId in _lastConditions.Keys.ToList())
                {
                    var (currentCondition, transitionEvent) = DetectOperatingConditionMultiSignal(
                        unitId, measurementData, timestamp);

                    if (transitionEvent != null)
                    {
                        await transitionWriter.WriteAsync(transitionEvent, stoppingToken);
                        Telemetry.TransitionsDetected.Add(1);
                    }

                    if (currentCondition != _lastConditions[unitId])
                    {
                        _conditionChangeCounter[unitId]++;

                        if (_conditionChangeCounter[unitId] >= _transientSettings.Value.TransitionConfirmationCount)
                        {
                            var transitionState = _transitionStates[unitId];

                            _logger.LogInformation(
                                "Unit {UnitId} confirmed condition change from {Old} to {New} (transition detected: {TransDetected}, GV rate: {GvRate:F2}%/s)",
                                unitId, _lastConditions[unitId], currentCondition,
                                transitionState.IsTransitionDetected, transitionState.GuideVaneOpeningRate);

                            var fromCondition = _lastConditions[unitId];
                            await dataStorageService.UpdateUnitCondition(unitId, currentCondition, true);
                            _lastConditions[unitId] = currentCondition;
                            _conditionChangeCounter[unitId] = 0;

                            transitionState.Reset();
                        }
                    }
                    else
                    {
                        _conditionChangeCounter[unitId] = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Modbus polling cycle");
                Telemetry.ModbusReadErrors.Add(1);
            }

            await Task.Delay(_modbusSettings.Value.ScanIntervalMs, stoppingToken);
        }

        writer.Complete();
        transitionWriter.Complete();
        _logger.LogInformation("Modbus Poller stopping");
    }

    private (UnitOperatingCondition Condition, TransitionDetectedEvent? TransitionEvent)
        DetectOperatingConditionMultiSignal(int unitId, List<MeasurementData> measurements, DateTime currentTime)
    {
        var unitMeasurements = measurements.Where(m => m.UnitId == unitId).ToList();
        var transitionState = _transitionStates[unitId];
        var settings = _transientSettings.Value;

        var speedPoint = unitMeasurements.FirstOrDefault(m =>
            _measurementPoints?.FirstOrDefault(p => p.Id == m.PointId)?.Type == MeasurementPointType.RotationalSpeed);
        var powerPoint = unitMeasurements.FirstOrDefault(m =>
            _measurementPoints?.FirstOrDefault(p => p.Id == m.PointId)?.Tag == "P");
        var guideVanePoint = unitMeasurements.FirstOrDefault(m =>
            _measurementPoints?.FirstOrDefault(p => p.Id == m.PointId)?.Type == MeasurementPointType.GuideVaneOpening);
        var ballValvePoint = unitMeasurements.FirstOrDefault(m =>
            _measurementPoints?.FirstOrDefault(p => p.Id == m.PointId)?.Type == MeasurementPointType.BallValveStatus);

        var breakerPoint = unitMeasurements.FirstOrDefault(m =>
        {
            var pt = _measurementPoints?.FirstOrDefault(p => p.Id == m.PointId);
            return pt?.Tag == "BREAKER" || pt?.Name.Contains("断路器") == true;
        });

        var currentGuideVaneOpening = guideVanePoint?.Value ?? _lastGuideVaneOpening.GetValueOrDefault(unitId);
        var currentBallValveStatus = ballValvePoint?.Value ?? _lastBallValveStatus.GetValueOrDefault(unitId);
        var currentBreakerStatus = breakerPoint?.Value ?? _lastBreakerStatus.GetValueOrDefault(unitId);

        var previousTime = _lastSampleTime.GetValueOrDefault(unitId, currentTime);
        var timeDelta = (currentTime - previousTime).TotalSeconds;
        if (timeDelta <= 0) timeDelta = 0.1;

        var previousGuideVaneOpening = _lastGuideVaneOpening.GetValueOrDefault(unitId, currentGuideVaneOpening);
        var guideVaneOpeningRate = Math.Abs(currentGuideVaneOpening - previousGuideVaneOpening) / timeDelta;

        var previousBallValveStatus = _lastBallValveStatus.GetValueOrDefault(unitId, currentBallValveStatus);
        var ballValveStatusChanged = Math.Abs(currentBallValveStatus - previousBallValveStatus) > 0.5;

        var previousBreakerStatus = _lastBreakerStatus.GetValueOrDefault(unitId, currentBreakerStatus);
        var breakerStatusChanged = Math.Abs(currentBreakerStatus - previousBreakerStatus) > 0.5;

        var guideVaneRateExceeded = guideVaneOpeningRate > settings.GuideVaneRateThreshold;
        var multiSignalTransition = guideVaneRateExceeded && (ballValveStatusChanged || breakerStatusChanged);

        TransitionDetectedEvent? transitionEvent = null;
        var fromCondition = _lastConditions?.GetValueOrDefault(unitId) ?? UnitOperatingCondition.Stopped;

        if (multiSignalTransition && !transitionState.IsTransitionDetected)
        {
            transitionState.IsTransitionDetected = true;
            transitionState.TransitionStartTime = currentTime;
            transitionState.GuideVaneOpeningRate = guideVaneOpeningRate;
            transitionState.BallValveChanged = ballValveStatusChanged;
            transitionState.BreakerChanged = breakerStatusChanged;

            var toCondition = DetermineCondition(speedPoint, powerPoint);

            transitionEvent = new TransitionDetectedEvent(
                unitId,
                fromCondition,
                toCondition,
                currentTime,
                guideVaneOpeningRate,
                ballValveStatusChanged,
                breakerStatusChanged);

            _logger.LogInformation(
                "Unit {UnitId}: Multi-signal transition detected at {Time} - GV rate: {Rate:F2}%/s, BallValve changed: {BVChanged}, Breaker changed: {BRChanged}",
                unitId, currentTime, guideVaneOpeningRate, ballValveStatusChanged, breakerStatusChanged);
        }
        else if (guideVaneRateExceeded && !transitionState.IsTransitionDetected)
        {
            transitionState.GuideVaneOpeningRate = guideVaneOpeningRate;
            transitionState.TransitionStartTime = currentTime;
        }

        _lastGuideVaneOpening[unitId] = currentGuideVaneOpening;
        _lastBallValveStatus[unitId] = currentBallValveStatus;
        _lastBreakerStatus[unitId] = currentBreakerStatus;
        _lastSampleTime[unitId] = currentTime;

        var condition = DetermineCondition(speedPoint, powerPoint);
        return (condition, transitionEvent);
    }

    private static UnitOperatingCondition DetermineCondition(MeasurementData? speedPoint, MeasurementData? powerPoint)
    {
        if (speedPoint == null || speedPoint.Value < 50)
            return UnitOperatingCondition.Stopped;

        if (powerPoint?.Value > 10)
            return UnitOperatingCondition.Turbine;
        if (powerPoint?.Value < -10)
            return UnitOperatingCondition.Pump;

        return UnitOperatingCondition.PhaseModulation;
    }

    private static async Task<float> ReadModbusValue(ModbusTcpService modbusService, int address)
    {
        try
        {
            var values = await modbusService.ReadFloatRegistersAsync(address, 1);
            return values[0];
        }
        catch
        {
            throw;
        }
    }

    private static double GenerateSimulatedValue(MeasurementPoint point, DateTime timestamp, int unitId)
    {
        var baseValue = point.SteadyStateValue;
        var random = new Random((int)(timestamp.Ticks % int.MaxValue) + point.Id + unitId * 1000);

        var noise = (random.NextDouble() - 0.5) * point.SteadyStateValue * 0.02;
        var wave = Math.Sin(timestamp.TimeOfDay.TotalSeconds * 2 + point.Id) * point.SteadyStateValue * 0.01;

        return baseValue + noise + wave;
    }

    private static PointStatus GetPointStatus(double deviation, double warningThreshold, double alarmThreshold)
    {
        if (deviation >= alarmThreshold)
            return PointStatus.Alarm;
        if (deviation >= warningThreshold)
            return PointStatus.Warning;
        return PointStatus.Normal;
    }

    private sealed class UnitTransitionState
    {
        public bool IsTransitionDetected { get; set; }
        public DateTime TransitionStartTime { get; set; }
        public double GuideVaneOpeningRate { get; set; }
        public bool BallValveChanged { get; set; }
        public bool BreakerChanged { get; set; }

        public void Reset()
        {
            IsTransitionDetected = false;
            TransitionStartTime = DateTime.MinValue;
            GuideVaneOpeningRate = 0;
            BallValveChanged = false;
            BreakerChanged = false;
        }
    }
}
