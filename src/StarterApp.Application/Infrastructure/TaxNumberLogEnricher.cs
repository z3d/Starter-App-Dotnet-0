using System.Runtime.CompilerServices;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Application.Infrastructure;

// What the mask over a line's text cannot see: a tax number logged as a number, one of another country known only by the name of its property or the words before it, and one in the text of an exception.
public sealed class TaxNumberLogEnricher : ILogEventEnricher
{
    private const int WordsBefore = 48;

    private static readonly ScalarValue Masked = new(PayloadSecretMasker.TaxNumberMask);

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        foreach (var (name, value) in logEvent.Properties.ToList())
        {
            var masked = Mask(name, value);
            if (!ReferenceEquals(masked, value))
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, masked));
        }

        MaskWhatTheTextNames(logEvent);

        if (logEvent.Exception is { } exception)
        {
            var text = exception.ToString();
            var masked = PayloadSecretMasker.MaskTaxNumbers(text);
            if (masked != text)
                ExceptionOf(logEvent) = new MaskedException(exception, masked);
        }
    }

    // "Refused SSN {Number}": the word is in the text of the line and the number in a property with another name.
    private static void MaskWhatTheTextNames(LogEvent logEvent)
    {
        var before = string.Empty;
        foreach (var token in logEvent.MessageTemplate.Tokens)
        {
            if (token is TextToken text)
            {
                before = text.Text.Length > WordsBefore ? text.Text[^WordsBefore..] : text.Text;
                continue;
            }

            if (token is PropertyToken property && before.Length > 0 && logEvent.Properties.TryGetValue(property.PropertyName, out var value) && value is ScalarValue { Value: not (null or bool) } scalar)
            {
                var number = Convert.ToString(scalar.Value, CultureInfo.InvariantCulture) ?? string.Empty;
                if (number.Length is > 0 and <= WordsBefore && PayloadSecretMasker.MaskTaxNumbers(before + number, tryCheckDigits: false) == before + PayloadSecretMasker.TaxNumberMask)
                    logEvent.AddOrUpdateProperty(new LogEventProperty(property.PropertyName, Masked));
            }

            before = string.Empty;
        }
    }

    private static LogEventPropertyValue Mask(string name, LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue { Value: null or bool or "" }:
                return value;
            case not null when PayloadSecretMasker.IsTaxNumberName(name):
                return Masked;
            case ScalarValue { Value: string text }:
                var masked = PayloadSecretMasker.MaskTaxNumbers(text);
                return masked == text ? value : new ScalarValue(masked);
            case ScalarValue { Value: long or int or uint or ulong or decimal } number:
                return PayloadSecretMasker.IsATaxNumber(name, Convert.ToString(number.Value, CultureInfo.InvariantCulture)!) ? Masked : value;
            case StructureValue structure:
                var members = structure.Properties.Select(member => new LogEventProperty(member.Name, Mask(member.Name, member.Value))).ToList();
                return members.Zip(structure.Properties).All(pair => ReferenceEquals(pair.First.Value, pair.Second.Value)) ? value : new StructureValue(members, structure.TypeTag);
            case SequenceValue sequence:
                var elements = sequence.Elements.Select(element => Mask(name, element)).ToList();
                return elements.Zip(sequence.Elements).All(pair => ReferenceEquals(pair.First, pair.Second)) ? value : new SequenceValue(elements);
            case DictionaryValue dictionary:
                var entries = dictionary.Elements.Select(entry => KeyValuePair.Create(entry.Key, Mask(entry.Key.Value?.ToString() ?? name, entry.Value))).ToList();
                return entries.Zip(dictionary.Elements).All(pair => ReferenceEquals(pair.First.Value, pair.Second.Value)) ? value : new DictionaryValue(entries);
            default:
                return value!;
        }
    }

    // An event's exception is read-only, and the sinks come from the configuration, where nothing can stand before them. If Serilog renames the field this throws, and SensitiveLogMaskingTests fails.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Exception>k__BackingField")]
    private static extern ref Exception? ExceptionOf(LogEvent logEvent);
}
