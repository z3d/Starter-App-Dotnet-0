using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using StarterApp.ServiceDefaults.Jobs;
using StarterApp.ServiceDefaults.Payloads;

namespace Microsoft.Extensions.Hosting;

public static class Extensions
{
    public static IHostApplicationBuilder AddServiceDefaults(this IHostApplicationBuilder builder)
    {
        builder.ConfigureOpenTelemetry();

        builder.Services.AddServiceDiscovery();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();

            http.AddServiceDiscovery();
        });

        // Replaced, not tried: AddServiceDiscovery has added the system clock, and a later TryAdd keeps this one.
        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(StarterApp.ServiceDefaults.DatabasePrecisionTimeProvider.Instance);

        return builder;
    }

    internal const string ServiceBusActivitySources = "Azure.Messaging.ServiceBus.*";

    private static IHostApplicationBuilder ConfigureOpenTelemetry(this IHostApplicationBuilder builder)
    {
        // The Azure SDK starts no span for a message unless this is on before its first client is built.
        AppContext.SetSwitch("Azure.Experimental.EnableActivitySource", true);

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(PayloadCaptureBackgroundQueue.MeterName)
                    .AddMeter(JobRunMetrics.MeterName);
            })
            .WithTracing(tracing =>
            {
                tracing.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddNpgsql()
                    .AddSource(ServiceBusActivitySources);
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    private static IHostApplicationBuilder AddOpenTelemetryExporters(this IHostApplicationBuilder builder)
    {
        var useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        if (useOtlpExporter)
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        return builder;
    }

    // For a host that logs without Serilog. Whatever logs, its lines reach no provider with a tax number in them.
    public static IHostApplicationBuilder AddMaskedLogging(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Singleton<ILoggerFactory>(provider => new MaskedLoggerFactory(new LoggerFactory(
            provider.GetServices<ILoggerProvider>(),
            provider.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>(),
            provider.GetService<IOptions<LoggerFactoryOptions>>(),
            provider.GetService<IExternalScopeProvider>()))));
        return builder;
    }

    public static IHostApplicationBuilder AddPayloadCapture(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<PayloadCaptureOptions>()
            .Bind(builder.Configuration.GetSection("PayloadCapture"))
            .ValidateDataAnnotations()
            .Validate(options => !options.RequireArchiveStore || PayloadArchiveConfiguration.IsConfigured(options, builder.Configuration),
                "PayloadCapture:RequireArchiveStore is true, but no payload archive connection string or account URI is configured.")
            .ValidateOnStart();

        builder.Services.TryAddSingleton<TimeProvider>(StarterApp.ServiceDefaults.DatabasePrecisionTimeProvider.Instance);
        builder.Services.AddSingleton<IPayloadRedactor, JsonPayloadRedactor>();
        builder.Services.AddSingleton(provider => new PayloadMemoryBudget(provider.GetRequiredService<IOptions<PayloadCaptureOptions>>().Value.MemoryBudgetBytes ?? PayloadMemoryBudget.DefaultBytes));
        builder.Services.AddSingleton<PayloadCaptureBackgroundQueue>();
        builder.Services.AddHostedService<PayloadCaptureBackgroundWriter>();
        builder.Services.AddSingleton<IPayloadCaptureSink, PayloadCaptureSink>();
        builder.Services.AddSingleton<IArtifactCaptureSink, ArtifactCaptureSink>();
        // One client per process. The health check reuses it, and its cached token.
        builder.Services.AddSingleton(provider => new PayloadArchiveClientProvider(
            PayloadArchiveConfiguration.CreateClient(
                provider.GetRequiredService<IOptions<PayloadCaptureOptions>>().Value,
                builder.Configuration)));

        builder.Services.AddSingleton<IPayloadArchiveStore>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<PayloadCaptureOptions>>();
            var client = provider.GetRequiredService<PayloadArchiveClientProvider>().Client;
            return client is not null
                ? new AzureBlobPayloadArchiveStore(client, options)
                : new NullPayloadArchiveStore();
        });

        return builder;
    }
}

