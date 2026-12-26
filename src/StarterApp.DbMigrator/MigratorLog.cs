using StarterApp.DbMigrator.Masks;

namespace StarterApp.DbMigrator;

// The logger a migration run writes to: the process's, unless the caller gave this flow one of its own.
// Serilog's static logger belongs to the whole process, and any web host stopping in it closes that logger for everybody.
public static class MigratorLog
{
    private static readonly AsyncLocal<ILogger?> Own = new();

    public static ILogger Current => Own.Value ?? Log.Logger;

    // PostgreSQL quotes the row that broke a rule, tax numbers and all.
    public static Serilog.Core.Logger Masked(Action<LoggerConfiguration> sinks) =>
        new LoggerConfiguration()
            .Enrich.With<TaxNumberLogEnricher>()
            .WriteTo.Sink(Serilog.Configuration.LoggerSinkConfiguration.Wrap(sink => new MaskedExceptionSink(sink), wrapped => wrapped.Logger(sinks)))
            .CreateLogger();

    public static void WriteTo(ILogger? logger) => Own.Value = logger;
}
