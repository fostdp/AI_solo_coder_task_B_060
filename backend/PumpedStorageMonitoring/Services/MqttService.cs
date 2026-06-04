using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Client;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Models;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace PumpedStorageMonitoring.Services;

public class MqttService : IDisposable
{
    private IMqttClient? _client;
    private readonly IOptions<MqttSettings> _settings;
    private readonly ILogger<MqttService> _logger;
    private readonly string _broker;
    private readonly int _port;
    private readonly string _clientId;
    private readonly string _topicPrefix;
    private int _globalSequence;

    public MqttService(IOptions<MqttSettings> settings, ILogger<MqttService> logger)
    {
        _settings = settings;
        _logger = logger;
        _broker = _settings.Value.Broker;
        _port = _settings.Value.Port;
        _clientId = _settings.Value.ClientId;
        _topicPrefix = _settings.Value.TopicPrefix;
        _globalSequence = 0;
    }

    public async Task ConnectAsync()
    {
        try
        {
            var factory = new MqttFactory();
            _client = factory.CreateMqttClient();

            var options = new MqttClientOptionsBuilder()
                .WithTcpServer(_broker, _port)
                .WithClientId(_clientId)
                .WithCleanSession(false)
                .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
                .WithSessionExpiryInterval(3600)
                .WithWillTopic($"{_topicPrefix}/system/status")
                .WithWillPayload(Encoding.UTF8.GetBytes(
                    JsonSerializer.Serialize(new
                    {
                        Service = _clientId,
                        Status = "offline",
                        Timestamp = DateTime.UtcNow
                    })))
                .WithWillQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce)
                .WithWillRetain(true)
                .Build();

            _client.ConnectedAsync += async e =>
            {
                _logger.LogInformation("MQTT client connected to {Broker}:{Port}", _broker, _port);
                var statusTopic = $"{_topicPrefix}/system/status";
                var onlinePayload = JsonSerializer.Serialize(new
                {
                    Service = _clientId,
                    Status = "online",
                    Timestamp = DateTime.UtcNow
                });
                var statusMessage = new MqttApplicationMessageBuilder()
                    .WithTopic(statusTopic)
                    .WithPayload(Encoding.UTF8.GetBytes(onlinePayload))
                    .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce)
                    .WithRetainFlag(true)
                    .Build();
                await _client.PublishAsync(statusMessage);
                await Task.CompletedTask;
            };

            _client.DisconnectedAsync += async e =>
            {
                _logger.LogWarning("MQTT client disconnected. Reason: {Reason}", e.Reason);
                await Task.CompletedTask;
            };

            await _client.ConnectAsync(options);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect to MQTT broker");
        }
    }

    public async Task PublishAlarm(AlarmEvent alarm)
    {
        if (_client == null || !_client.IsConnected)
        {
            _logger.LogWarning("MQTT client not connected, skipping alarm publish");
            return;
        }

        try
        {
            var topic = $"{_topicPrefix}/unit{alarm.UnitId}/alarms";
            var sequence = Interlocked.Increment(ref _globalSequence);

            var payload = JsonSerializer.Serialize(new
            {
                Sequence = sequence,
                alarm.Id,
                alarm.UnitId,
                alarm.PointId,
                alarm.PointName,
                Level = (int)alarm.Level,
                LevelName = alarm.Level.ToString(),
                alarm.Description,
                alarm.CurrentValue,
                alarm.ThresholdValue,
                StartTime = alarm.StartTime.ToString("o"),
                alarm.IsActive,
                Timestamp = DateTime.UtcNow.ToString("o")
            });

            var message = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(Encoding.UTF8.GetBytes(payload))
                .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce)
                .WithRetainFlag(false)
                .Build();

            await _client.PublishAsync(message);
            _logger.LogInformation("Alarm published to MQTT topic {Topic}, sequence {Seq}", topic, sequence);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish alarm to MQTT");
        }
    }

    public async Task PublishUnitStatus(int unitId, UnitStatus status)
    {
        if (_client == null || !_client.IsConnected)
        {
            return;
        }

        try
        {
            var topic = $"pumped_storage/status/unit{unitId}";
            var sequence = Interlocked.Increment(ref _globalSequence);
            var payload = JsonSerializer.Serialize(new
            {
                Sequence = sequence,
                status.UnitId,
                status.UnitName,
                CurrentCondition = (int)status.CurrentCondition,
                ConditionName = status.CurrentCondition.ToString(),
                status.IsInTransition,
                status.AlarmCount,
                status.WarningCount,
                Timestamp = DateTime.UtcNow.ToString("o")
            });

            var message = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(Encoding.UTF8.GetBytes(payload))
                .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce)
                .WithRetainFlag(true)
                .Build();

            await _client.PublishAsync(message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish unit status to MQTT");
        }
    }

    public void Dispose()
    {
        _client?.DisconnectAsync().Wait();
        _client?.Dispose();
    }
}
