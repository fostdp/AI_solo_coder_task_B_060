using System.IO.Compression;
using System.Text.Json.Serialization;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using PumpedStorageMonitoring.Channels;
using PumpedStorageMonitoring.Configuration;
using PumpedStorageMonitoring.Data;
using PumpedStorageMonitoring.Modules;
using PumpedStorageMonitoring.Services;
using PumpedStorageMonitoring.ModuleConfiguration;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.JsonSerializerOptions.NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals;
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.Configure<ModbusSettings>(
    builder.Configuration.GetSection("Modbus"));
builder.Services.Configure<MqttSettings>(
    builder.Configuration.GetSection("MQTT"));
builder.Services.Configure<AlarmSettings>(
    builder.Configuration.GetSection("AlarmSettings"));
builder.Services.Configure<TransientAnalysisSettings>(
    builder.Configuration.GetSection("TransientAnalysis"));
builder.Services.Configure<CavitationSettings>(
    builder.Configuration.GetSection("CavitationSettings"));
builder.Services.Configure<SynergisticControlSettings>(
    builder.Configuration.GetSection("SynergisticControlSettings"));
builder.Services.Configure<TorsionalVibrationSettings>(
    builder.Configuration.GetSection("TorsionalVibrationSettings"));
builder.Services.Configure<BlackStartSettings>(
    builder.Configuration.GetSection("BlackStartSettings"));

builder.Services.AddSingleton<ChannelHub>();

builder.Services.AddSingleton<DatabaseContext>();
builder.Services.AddSingleton<ModbusTcpService>();
builder.Services.AddSingleton<TransientAnalysisService>();
builder.Services.AddSingleton<AlarmService>();
builder.Services.AddSingleton<MqttService>();
builder.Services.AddSingleton<DataStorageService>();
builder.Services.AddSingleton<CavitationMonitoringService>();
builder.Services.AddSingleton<SynergisticControlService>();
builder.Services.AddSingleton<TorsionalVibrationService>();
builder.Services.AddSingleton<BlackStartAssessmentService>();

builder.Services.AddHostedService<ModbusPoller>();
builder.Services.AddHostedService<DataPersistenceWorker>();
builder.Services.AddHostedService<TransientAnalyzer>();
builder.Services.AddHostedService<AlarmPublisher>();
builder.Services.AddHostedService<CavitationMonitor>();
builder.Services.AddHostedService<TorsionalVibrationMonitor>();
builder.Services.AddHostedService<SynergisticControlOptimizer>();
builder.Services.AddHostedService<BlackStartEvaluator>();

builder.Services.AddMonitoringModules();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource
        .AddService(
            serviceName: builder.Configuration["OTEL_SERVICE_NAME"] ?? "pumped-storage-monitor",
            serviceVersion: typeof(Program).Assembly.GetName().Version?.ToString() ?? "1.0.0"))
    .WithTracing(tracing =>
    {
        tracing
            .AddAspNetCoreInstrumentation(options =>
            {
                options.Filter = ctx =>
                    !ctx.Request.Path.StartsWithSegments("/health")
                    && !ctx.Request.Path.StartsWithSegments("/metrics");
            })
            .AddHttpClientInstrumentation()
            .AddSqlClientInstrumentation()
            .AddSource("PumpedStorageMonitoring.ModbusPoller")
            .AddSource("PumpedStorageMonitoring.TransientAnalyzer")
            .AddSource("PumpedStorageMonitoring.AlarmPublisher")
            .AddSource("PumpedStorageMonitoring.DataPersistence")
            .AddSource("PumpedStorageMonitoring.CavitationMonitor")
            .AddSource("PumpedStorageMonitoring.TorsionalMonitor")
            .AddSource("PumpedStorageMonitoring.SynergisticControl")
            .AddSource("PumpedStorageMonitoring.BlackStartAssessment");

        var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        if (!string.IsNullOrEmpty(otlpEndpoint))
        {
            tracing.AddOtlpExporter(options =>
            {
                options.Endpoint = new Uri(otlpEndpoint);
                options.Protocol = OtlpExportProtocol.Grpc;
            });
        }
    })
    .WithMetrics(metrics =>
    {
        metrics
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddMeter("PumpedStorageMonitoring.Metrics");

        var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        if (!string.IsNullOrEmpty(otlpEndpoint))
        {
            metrics.AddOtlpExporter(options =>
            {
                options.Endpoint = new Uri(otlpEndpoint);
                options.Protocol = OtlpExportProtocol.Grpc;
            });
        }
    });

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = new[]
    {
        "text/html",
        "text/css",
        "text/javascript",
        "application/javascript",
        "application/json",
        "image/svg+xml",
        "text/plain"
    };
});

builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Fastest;
});
builder.Services.Configure<GzipCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Optimal;
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowAll");

app.UseResponseCompression();

app.UseAuthorization();

app.MapControllers();

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var headers = ctx.Context.Response.GetTypedHeaders();
        headers.CacheControl = new Microsoft.Net.Http.Headers.CacheControlHeaderValue
        {
            Public = true,
            MaxAge = TimeSpan.FromMinutes(5)
        };
    }
});

app.Run();
