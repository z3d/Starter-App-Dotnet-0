using System.Collections;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace StarterApp.ServiceDefaults.Payloads;

// The API's masks are Serilog's (SerilogConfiguration). A host without it, such as the worker, logs through this: what a line says, its values and its exception reach no provider with a tax number in them.
public sealed class MaskedLoggerFactory : ILoggerFactory
{
    private readonly ILoggerFactory _inner;

    public MaskedLoggerFactory(ILoggerFactory inner)
    {
        _inner = inner;
    }

    public ILogger CreateLogger(string categoryName) => new MaskedLogger(_inner.CreateLogger(categoryName));

    public void AddProvider(ILoggerProvider provider) => _inner.AddProvider(provider);

    public void Dispose() => _inner.Dispose();

    private sealed class MaskedLogger(ILogger inner) : ILogger
    {
        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => state is IEnumerable<KeyValuePair<string, object?>> values ? inner.BeginScope(new MaskedState(PayloadSecretMasker.MaskTaxNumbers(state.ToString() ?? string.Empty), values)) : inner.BeginScope(state);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            if (!inner.IsEnabled(logLevel))
                return;
            var values = (state as IEnumerable<KeyValuePair<string, object?>> ?? []).ToList();
            var text = formatter(state, exception);
            // A value known for a tax number by its name alone reads as any other number in the line.
            foreach (var (name, value) in values.Where(value => PayloadSecretMasker.IsTaxNumberName(value.Key)))
                if (Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } number && value is not bool)
                    text = text.Replace(number, PayloadSecretMasker.TaxNumberMask, StringComparison.Ordinal);
            inner.Log(logLevel, eventId, new MaskedState(PayloadSecretMasker.MaskTaxNumbers(text), values), MaskedException.Of(exception), static (masked, _) => masked.ToString());
        }
    }

    // The template of the line, which is among them, is kept.
    private sealed class MaskedState(string text, IEnumerable<KeyValuePair<string, object?>> values) : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly List<KeyValuePair<string, object?>> _values = [.. values.Select(value => KeyValuePair.Create(value.Key, Masked(value.Key, value.Value)))];

        public int Count => _values.Count;

        public KeyValuePair<string, object?> this[int index] => _values[index];

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _values.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public override string ToString() => text;

        private static object? Masked(string name, object? value) => value switch
        {
            null or bool or "" => value,
            string said => PayloadSecretMasker.IsTaxNumberName(name) ? PayloadSecretMasker.TaxNumberMask : PayloadSecretMasker.MaskTaxNumbers(said),
            int or uint or long or ulong or decimal => PayloadSecretMasker.IsATaxNumber(name, Convert.ToString(value, CultureInfo.InvariantCulture)!) ? PayloadSecretMasker.TaxNumberMask : value,
            _ => PayloadSecretMasker.IsTaxNumberName(name) ? PayloadSecretMasker.TaxNumberMask : value,
        };
    }
}
