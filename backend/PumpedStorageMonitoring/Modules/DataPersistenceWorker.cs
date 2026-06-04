using System.Diagnostics;
using System.Threading.Channels;
using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Models;
using PumpedStorageMonitoring.Services;

namespace PumpedStorageMonitoring.Modules;

public class DataPersistenceWorker : BackgroundService
{
    private readonly ChannelHub _channelHub;
    private readonly DataStorageService _dataStorageService;
    private readonly TransientAnalysisService _transientAnalysisService;
    private readonly ILogger<DataPersistenceWorker> _logger;

    public DataPersistenceWorker(
        ChannelHub channelHub,
        DataStorageService dataStorageService,
        TransientAnalysisService transientAnalysisService,
        ILogger<DataPersistenceWorker> logger)
    {
        _channelHub = channelHub;
        _dataStorageService = dataStorageService;
        _transientAnalysisService = transientAnalysisService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Data Persistence Worker starting");

        var reader = _channelHub.MeasurementBatchChannel.Reader;

        while (await reader.WaitToReadAsync(stoppingToken))
        {
            while (reader.TryRead(out var batch))
            {
                try
                {
                    using var activity = Telemetry.DataPersistenceActivitySource.StartActivity("PersistBatch");
                    activity?.SetTag("batch.size", batch.Measurements.Count);

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    await _dataStorageService.InsertMeasurementData(batch.Measurements);
                    sw.Stop();

                    Telemetry.DataPointsWritten.Add(batch.Measurements.Count);
                    Telemetry.DbWriteDuration.Record(sw.Elapsed.TotalMilliseconds);

                    await ProcessTransientBuffer(batch.Measurements);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error persisting measurement batch");
                }
            }
        }

        _logger.LogInformation("Data Persistence Worker stopping");
    }

    private Task ProcessTransientBuffer(List<MeasurementData> measurements)
    {
        var unitGroups = measurements.GroupBy(m => m.UnitId);
        foreach (var group in unitGroups)
        {
            _transientAnalysisService.AddToBuffer(group.Key, group);
        }
        return Task.CompletedTask;
    }
}
