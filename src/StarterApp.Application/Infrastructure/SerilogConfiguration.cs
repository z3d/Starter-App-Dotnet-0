using Microsoft.Extensions.Primitives;
using Serilog.Configuration;
using Serilog.Core;
using Serilog.Enrichers.Sensitive;

namespace StarterApp.Application.Infrastructure;

// Both the host and SensitiveLogMaskingTests call Apply, so the tests run the same logging pipeline as production.
public static class SerilogConfiguration
{
    // The levels, filters and masks are the outer logger's. Every sink is an inner logger's, behind MaskedExceptionSink, so none is handed what is not masked, a sink registered as a service included; one added to loggerConfiguration itself would be.
    public static void Apply(LoggerConfiguration loggerConfiguration, IConfiguration configuration, IServiceProvider? services = null, ILogEventSink? also = null)
    {
        ArgumentNullException.ThrowIfNull(loggerConfiguration);
        loggerConfiguration.ReadFrom.Configuration(Part(configuration, sinks: false));

        if (services is not null)
            loggerConfiguration.ReadFrom.Services(new WithoutSinks(services));

        loggerConfiguration
            .Enrich.FromLogContext()
            .Enrich.WithSensitiveDataMasking(options => options.MaskingOperators.Add(new TaxNumberMaskingOperator()))
            .Enrich.With<TaxNumberLogEnricher>();

        loggerConfiguration.WriteTo.Sink(LoggerSinkConfiguration.Wrap(sink => new MaskedExceptionSink(sink), wrapped => wrapped.Logger(sinks =>
        {
            sinks.ReadFrom.Configuration(Part(configuration, sinks: true)).MinimumLevel.Verbose();
            if (also is not null)
                sinks.WriteTo.Sink(also);
            foreach (var sink in services?.GetServices<ILogEventSink>() ?? [])
                sinks.WriteTo.Sink(sink);

            var seqUrl = configuration["SEQ_URL"] ?? configuration["SeqUrl"];
            if (!string.IsNullOrEmpty(seqUrl))
                sinks.WriteTo.Seq(seqUrl);
        })));
    }

    private static IConfiguration Part(IConfiguration configuration, bool sinks) =>
        new ConfigurationBuilder().Add(new SerilogSettings(configuration, sinks)).Build();

    // What names the sinks, or everything else. A level changed in appsettings.json while the API runs still counts: these are read again when the configuration is.
    private sealed class SerilogSettings : ConfigurationProvider, IConfigurationSource
    {
        private readonly IConfiguration _configuration;
        private readonly bool _sinks;

        public SerilogSettings(IConfiguration configuration, bool sinks)
        {
            _configuration = configuration;
            _sinks = sinks;
            // Watched for as long as the logger is there, which is as long as the API runs.
            _ = ChangeToken.OnChange(configuration.GetReloadToken, () =>
            {
                Load();
                OnReload();
            });
        }

        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

        public override void Load() =>
            Data = _configuration.GetSection("Serilog").AsEnumerable().Where(setting => setting.Value is not null && IsMine(setting.Key)).ToDictionary(setting => setting.Key, setting => setting.Value, StringComparer.OrdinalIgnoreCase);

        private bool IsMine(string key)
        {
            var name = key.Split(':') is { Length: > 1 } parts ? parts[1] : string.Empty;
            return name.StartsWith("Using", StringComparison.OrdinalIgnoreCase) || (name.StartsWith("WriteTo", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AuditTo", StringComparison.OrdinalIgnoreCase)) == _sinks;
        }
    }

    // A sink registered as a service goes behind the masks with the others.
    private sealed class WithoutSinks(IServiceProvider services) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IEnumerable<ILogEventSink>) ? Array.Empty<ILogEventSink>() : services.GetService(serviceType);
    }
}
