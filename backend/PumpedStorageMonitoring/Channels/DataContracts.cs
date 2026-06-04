using PumpedStorageMonitoring.Models;

namespace PumpedStorageMonitoring.Channels;

public record MeasurementBatch(
    DateTime Timestamp,
    List<MeasurementData> Measurements);

public record TransitionDetectedEvent(
    int UnitId,
    UnitOperatingCondition FromCondition,
    UnitOperatingCondition ToCondition,
    DateTime TransitionStartTime,
    double GuideVaneOpeningRate,
    bool BallValveChanged,
    bool BreakerChanged);

public record TransientAnalysisCompletedEvent(
    int UnitId,
    TransientAnalysisResult Result);

public record AlarmTriggeredEvent(
    AlarmEvent Alarm);

public record CavitationDetectedEvent(
    int UnitId,
    CavitationMonitoringResult Result);

public record TorsionalVibrationEvent(
    int UnitId,
    TorsionalVibrationResult Result);

public record SynergisticControlAvailableEvent(
    int UnitId,
    UnitOperatingCondition FromCondition,
    UnitOperatingCondition ToCondition,
    SynergisticControlResult Result);

public record BlackStartStatusChangedEvent(
    int UnitId,
    BlackStartReadiness NewStatus,
    double ReadinessScore);

public class ChannelHub
{
    public Channel<MeasurementBatch> MeasurementBatchChannel { get; } =
        Channel.CreateUnbounded<MeasurementBatch>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = false
        });

    public Channel<TransitionDetectedEvent> TransitionDetectedChannel { get; } =
        Channel.CreateUnbounded<TransitionDetectedEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });

    public Channel<TransientAnalysisCompletedEvent> TransientAnalysisCompletedChannel { get; } =
        Channel.CreateUnbounded<TransientAnalysisCompletedEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });

    public Channel<AlarmTriggeredEvent> AlarmTriggeredChannel { get; } =
        Channel.CreateUnbounded<AlarmTriggeredEvent>(new UnboundedChannelOptions
        {
            SingleWriter = false,
            SingleReader = true
        });

    public Channel<CavitationDetectedEvent> CavitationDetectedChannel { get; } =
        Channel.CreateUnbounded<CavitationDetectedEvent>(new UnboundedChannelOptions
        {
            SingleWriter = false,
            SingleReader = true
        });

    public Channel<TorsionalVibrationEvent> TorsionalVibrationChannel { get; } =
        Channel.CreateUnbounded<TorsionalVibrationEvent>(new UnboundedChannelOptions
        {
            SingleWriter = false,
            SingleReader = true
        });

    public Channel<SynergisticControlAvailableEvent> SynergisticControlChannel { get; } =
        Channel.CreateUnbounded<SynergisticControlAvailableEvent>(new UnboundedChannelOptions
        {
            SingleWriter = false,
            SingleReader = true
        });

    public Channel<BlackStartStatusChangedEvent> BlackStartStatusChannel { get; } =
        Channel.CreateUnbounded<BlackStartStatusChangedEvent>(new UnboundedChannelOptions
        {
            SingleWriter = false,
            SingleReader = true
        });
}
