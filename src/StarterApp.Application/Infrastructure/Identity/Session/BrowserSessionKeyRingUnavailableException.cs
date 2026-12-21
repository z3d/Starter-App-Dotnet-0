namespace StarterApp.Application.Infrastructure.Identity.Session;

public sealed class BrowserSessionKeyRingUnavailableException : Exception
{
    public BrowserSessionKeyRingUnavailableException(Exception innerException)
        : base("The session key ring could not be used: its key could not be unwrapped or the ring could not be read.", innerException)
    {
    }
}
