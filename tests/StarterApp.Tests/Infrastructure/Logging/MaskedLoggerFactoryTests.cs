using Microsoft.Extensions.Logging;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace StarterApp.Tests.Infrastructure.Logging;

public class MaskedLoggerFactoryTests
{
    [Fact]
    public void TheWorkersLogger_MasksALineItsValuesAndItsException()
    {
        var provider = new CollectingProvider();
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(null);
        builder.Logging.AddProvider(provider);
        builder.AddMaskedLogging();
        using var host = builder.Build();

        host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Worker").LogError(new InvalidOperationException("TFN 123 456 782"), "Kept {Nino} for {Name}, TFN {Number}, order {OrderId}", "QQ123456C", "Ada", 123456782, 42);

        var line = Assert.Single(provider.Lines);
        Assert.DoesNotMatch("QQ123456C|123 ?456 ?782", line);
        Assert.Matches("Ada.*order 42.*OrderId=42", line);
    }

    private sealed class CollectingProvider : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {string.Join(' ', ((IEnumerable<KeyValuePair<string, object?>>)state!).Select(value => $"{value.Key}={value.Value}"))} {exception}".ReplaceLineEndings(" "));
    }
}
