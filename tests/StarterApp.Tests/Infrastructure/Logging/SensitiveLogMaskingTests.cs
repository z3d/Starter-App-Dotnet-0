using System.Globalization;
using Serilog.Core;

namespace StarterApp.Tests.Infrastructure.Logging;

// Behavioural guard for sensitive-data masking: builds a logger through the SAME composition the
// API host uses (SerilogConfiguration.Apply) on top of the committed appsettings.json, logs an
// email address, and asserts the rendered output is masked. This catches both code drift (the
// masking enricher dropped from the pipeline) and config drift (a committed logging change that
// stops the masking from binding) — a wiring that merely compiles proves neither.
public class SensitiveLogMaskingTests
{
    [Fact]
    public void ApiLoggerComposition_WithCommittedAppSettings_MasksEmailAddressesInRenderedOutput()
    {
        var events = new List<LogEvent>();

        using (var logger = BuildApiLogger(events))
        {
            logger.Information("Customer contact updated to {Email}", "ada.lovelace@example.com");
        }

        var rendered = Assert.Single(events).RenderMessage();
        Assert.DoesNotContain("ada.lovelace@example.com", rendered);
        Assert.Contains("***MASKED***", rendered);
    }

    [Fact]
    public void ApiLoggerComposition_WithCommittedAppSettings_MasksATaxNumber_AndEmailStill()
    {
        var events = new List<LogEvent>();

        using (var logger = BuildApiLogger(events))
            logger.Information("Refused {Reason} for {Email}", "TFN 123 456 782 is not theirs", "ada.lovelace@example.com");

        var rendered = Assert.Single(events).RenderMessage();
        Assert.DoesNotMatch("123 ?456 ?782|ada\\.lovelace@", rendered);
        Assert.Contains("is not theirs", rendered);
    }

    [Fact]
    public void ApiLoggerComposition_WithCommittedAppSettings_LeavesNonSensitiveContentReadable()
    {
        var events = new List<LogEvent>();

        using (var logger = BuildApiLogger(events))
        {
            logger.Information("Order {OrderId} moved to {Status}", 12345, "Shipped");
        }

        var rendered = Assert.Single(events).RenderMessage();
        Assert.Contains("12345", rendered);
        Assert.Contains("Shipped", rendered);
    }

    [Fact]
    public void ATaxNumberLoggedAsANumber_OrKnownOnlyByItsName_IsMasked()
    {
        var rendered = Rendered(logger =>
        {
            logger.Information("Kept {TaxFileNumber}", 123456782);
            logger.Information("Kept {TaxFileNumber}", 87654321L);
            logger.Information("Kept {Reading}", 123456782);
            logger.Information("Kept {SocialSecurityNumber} and {Nino}", "078-05-1120", "QQ123456C");
            logger.Information("Refused SSN {Number}", 78051120);
            logger.Information("Kept {@Holder}", new { Name = "Ada", TaxIdentificationNumber = "078-05-1120", Others = new[] { new { Tfn = 123456782 } } });
        });

        Assert.DoesNotMatch("123456782|87654321|078-05-1120|QQ123456C|78051120", rendered);
        Assert.Contains("Ada", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void ANumberThatIsNoTaxNumber_IsLeft()
    {
        var rendered = Rendered(logger => logger.Information("{TaxFileNumberGiven} {CustomerId} {AccountNumber} {Count} {MaskedTaxFileNumber}", true, 123456782, 123456782, 123456782, "ends 782"));

        Assert.Equal("True 123456782 123456782 123456782 \"ends 782\"", rendered.Trim());
    }

    [Fact]
    public void ATaxNumberInTheTextOfAnException_IsMasked_AndTheRestIsKept()
    {
        var events = new List<LogEvent>();
        using (var logger = BuildApiLogger(events))
        {
            logger.Error(new InvalidOperationException("Refused TFN 123 456 782", new ArgumentException("social security number 078-05-1120 is not theirs")), "Failed");
            logger.Error(new InvalidOperationException("Nothing in this one"), "Failed");
        }

        var masked = events[0].Exception!;
        Assert.DoesNotMatch("123 ?456 ?782|078-05-1120", masked + masked.Message);
        Assert.Matches("InvalidOperationException.*ArgumentException.*is not theirs", masked.ToString().ReplaceLineEndings(" "));
        Assert.IsType<InvalidOperationException>(events[1].Exception);
    }

    // The host adds what is registered as a sink, and changes a level when appsettings.json does.
    [Fact]
    public void ASinkRegisteredAsAService_IsBehindTheMasks_AndAChangedLevelCountsWithoutARestart()
    {
        var events = new List<LogEvent>();
        var settings = new Dictionary<string, string?> { ["Serilog:MinimumLevel:Default"] = "Information" };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var services = new ServiceCollection().AddSingleton<ILogEventSink>(new CollectingSink(events)).BuildServiceProvider();
        var loggerConfiguration = new LoggerConfiguration();
        SerilogConfiguration.Apply(loggerConfiguration, configuration, services);
        using var logger = loggerConfiguration.CreateLogger();

        logger.Error(new InvalidOperationException("Refused TFN 123 456 782"), "Failed");
        logger.Debug("Not yet");
        configuration["Serilog:MinimumLevel:Default"] = "Debug";
        configuration.Reload();
        logger.Debug("Now");

        Assert.Equal(["Failed", "Now"], events.Select(entry => entry.RenderMessage(CultureInfo.InvariantCulture)));
        Assert.DoesNotContain("123 456 782", events[0].Exception!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheMigratorsLogger_MasksTheRowPostgresQuotes()
    {
        var events = new List<LogEvent>();
        using (var logger = StarterApp.DbMigrator.MigratorLog.Masked(sinks => sinks.WriteTo.Sink(new CollectingSink(events))))
            logger.Fatal(new InvalidOperationException("Failing row contains (7, Ada, 123456782)."), "Failed with {TaxFileNumber}", 123456782);

        var entry = Assert.Single(events);
        Assert.DoesNotContain("123456782", entry.RenderMessage(CultureInfo.InvariantCulture) + entry.Exception, StringComparison.Ordinal);
    }

    private static string Rendered(Action<Logger> log)
    {
        var events = new List<LogEvent>();
        using (var logger = BuildApiLogger(events))
            log(logger);
        return string.Join('\n', events.Select(entry => entry.RenderMessage(CultureInfo.InvariantCulture)));
    }

    internal static Logger BuildApiLogger(List<LogEvent> events)
    {
        var appSettingsPath = Path.Combine(TestPaths.RepoRoot, "src", "StarterApp.Api", "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(appSettingsPath).Build();
        var loggerConfiguration = new LoggerConfiguration();

        SerilogConfiguration.Apply(loggerConfiguration, configuration, also: new CollectingSink(events));

        return loggerConfiguration.CreateLogger();
    }

    private sealed class CollectingSink(List<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Add(logEvent);
    }
}
