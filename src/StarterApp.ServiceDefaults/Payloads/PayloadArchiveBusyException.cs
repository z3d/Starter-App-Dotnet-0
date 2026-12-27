namespace StarterApp.ServiceDefaults.Payloads;

// Too many large bodies are being read for the archive. Nothing has been done with this one, and nothing may be: what is done is in the archive.
public sealed class PayloadArchiveBusyException : Exception
{
    public PayloadArchiveBusyException()
        : base("Too many large requests are being handled at once, so this one was not started and nothing was done. Send it again in a moment.")
    {
    }
}
