#if DBMIGRATOR
namespace StarterApp.DbMigrator.Masks;
#else
namespace StarterApp.ServiceDefaults.Payloads;
#endif

// Stands in a log for an exception whose text held a tax number. It is never thrown.
public sealed class MaskedException : Exception
{
    private readonly string _text;

    private MaskedException(Exception exception, string text)
        : base($"{exception.GetType().FullName}: {PayloadSecretMasker.MaskTaxNumbers(exception.Message)}")
    {
        _text = text;
    }

    // The exception itself when there is nothing in it to mask.
    public static Exception? Of(Exception? exception)
    {
        if (exception is null)
            return null;
        var text = exception.ToString();
        var masked = PayloadSecretMasker.MaskTaxNumbers(text);
        return masked == text ? exception : new MaskedException(exception, masked);
    }

    public override string ToString() => _text;
}
