using Serilog.Core;
using Serilog.Formatting.Display;

namespace StarterApp.Tests;

public sealed class TestOutputSink(ITestOutputHelper output) : ILogEventSink
{
    private readonly MessageTemplateTextFormatter _formatter = new("{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}");

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        _formatter.Format(logEvent, writer);
        output.WriteLine(writer.ToString().TrimEnd());
    }
}
