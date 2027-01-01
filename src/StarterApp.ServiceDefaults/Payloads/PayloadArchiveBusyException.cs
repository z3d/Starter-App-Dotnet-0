namespace StarterApp.ServiceDefaults.Payloads;

// Too many large bodies are being read for the archive. Nothing has been done with this one, and nothing may be: what is done is in the archive.
public sealed class PayloadArchiveBusyException : Exception
{
    public PayloadArchiveBusyException()
        : base("Too many large requests are being handled at once, so this one was not started and nothing was done. Send it again in a moment.")
    {
    }

    private PayloadArchiveBusyException(string message)
        : base(message)
    {
    }

    // The body did not arrive in the time it has: 408 and not 503.
    public bool TookTooLong { get; private init; }

    public static PayloadArchiveBusyException TooSlow() =>
        new("The request took too long to arrive, so it was not started and nothing was done. Send it again.") { TookTooLong = true };
}
