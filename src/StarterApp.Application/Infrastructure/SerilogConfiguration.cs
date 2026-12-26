using Serilog.Configuration;
using Serilog.Core;
using Serilog.Enrichers.Sensitive;

namespace StarterApp.Application.Infrastructure;

// Both the host and SensitiveLogMaskingTests call Apply, so the tests run the same logging pipeline as production.
public static class SerilogConfiguration
{
    // The levels, filters and masks are the outer logger's. Every sink is an inner logger's, behind MaskedExceptionSink, so none is handed what is not masked; a sink added to loggerConfiguration itself would be.
    public static void Apply(LoggerConfiguration loggerConfiguration, IConfiguration configuration, IServiceProvider? services = null, ILogEventSink? also = null)
    {
        ArgumentNullException.ThrowIfNull(loggerConfiguration);
        loggerConfiguration.ReadFrom.Configuration(Part(configuration, sinks: false));

        if (services is not null)
            loggerConfiguration.ReadFrom.Services(services);

        loggerConfiguration
            .Enrich.FromLogContext()
            .Enrich.WithSensitiveDataMasking(options => options.MaskingOperators.Add(new TaxNumberMaskingOperator()))
            .Enrich.With<TaxNumberLogEnricher>();

        loggerConfiguration.WriteTo.Sink(LoggerSinkConfiguration.Wrap(sink => new MaskedExceptionSink(sink), wrapped => wrapped.Logger(sinks =>
        {
            sinks.ReadFrom.Configuration(Part(configuration, sinks: true)).MinimumLevel.Verbose();
            if (also is not null)
                sinks.WriteTo.Sink(also);

            var seqUrl = configuration["SEQ_URL"] ?? configuration["SeqUrl"];
            if (!string.IsNullOrEmpty(seqUrl))
                sinks.WriteTo.Seq(seqUrl);
        })));
    }

    private static IConfiguration Part(IConfiguration configuration, bool sinks) =>
        new ConfigurationBuilder().AddInMemoryCollection(configuration.GetSection("Serilog").AsEnumerable().Where(setting => setting.Value is not null).Where(setting =>
        {
            var name = setting.Key.Split(':') is { Length: > 1 } parts ? parts[1] : string.Empty;
            return name.StartsWith("Using", StringComparison.OrdinalIgnoreCase) || (name.StartsWith("WriteTo", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AuditTo", StringComparison.OrdinalIgnoreCase)) == sinks;
        })).Build();
}
