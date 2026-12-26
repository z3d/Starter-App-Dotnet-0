using Serilog.Core;
using Serilog.Events;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Application.Infrastructure;

// Stands before every sink: the text of an exception is masked here, since an enricher cannot change it.
public sealed class MaskedExceptionSink : ILogEventSink, IDisposable
{
    private readonly ILogEventSink _sinks;

    public MaskedExceptionSink(ILogEventSink sinks)
    {
        _sinks = sinks;
    }

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        _sinks.Emit(Masked(logEvent));
    }

    public void Dispose() => (_sinks as IDisposable)?.Dispose();

    private static LogEvent Masked(LogEvent logEvent)
    {
        if (logEvent.Exception is not { } exception)
            return logEvent;
        var text = exception.ToString();
        var masked = PayloadSecretMasker.MaskTaxNumbers(text);
        return masked == text
            ? logEvent
            : new LogEvent(logEvent.Timestamp, logEvent.Level, new MaskedException(exception, masked), logEvent.MessageTemplate, logEvent.Properties.Select(property => new LogEventProperty(property.Key, property.Value)), logEvent.TraceId ?? default, logEvent.SpanId ?? default);
    }
}
