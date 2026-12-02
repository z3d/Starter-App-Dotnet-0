namespace StarterApp.Tests.Infrastructure.Outbound;

// What AddStandardResilienceHandler gives a client when nothing configures it: the values the tests drive the fake clock by.
public static class Standard
{
    public const int Attempts = 4;
    public const int ConcurrencyLimit = 1000;
    public const int BreakerMinimumThroughput = 100;
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(30);
}
