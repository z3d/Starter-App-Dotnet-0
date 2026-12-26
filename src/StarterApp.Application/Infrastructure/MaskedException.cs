using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Application.Infrastructure;

// Stands in a log event for an exception whose text held a tax number. It is never thrown.
public sealed class MaskedException : Exception
{
    private readonly string _text;

    public MaskedException(Exception exception, string text)
        : base($"{exception?.GetType().FullName}: {PayloadSecretMasker.MaskTaxNumbers(exception?.Message ?? string.Empty)}")
    {
        _text = text;
    }

    public override string ToString() => _text;
}
