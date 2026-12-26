namespace StarterApp.ServiceDefaults.Payloads;

// Masking a body takes up to fifty times its size for a moment, and anybody may send many at once. So only so many are masked at a time in the whole process, and a request waits a moment for its place and never for long.
internal static class MaskingPlaces
{
    public const int AtOnce = 8;
    public const string TooMany = "[left out: too many at once were being read to mask what is private in them]";

    public static readonly TimeSpan AMoment = TimeSpan.FromMilliseconds(250);

    private static readonly SemaphoreSlim Places = new(AtOnce, AtOnce);

    // A channel that must have its record waits until there is a place; any other for a moment. False when there was none.
    public static Task<bool> TakeAsync(bool untilThereIsOne, CancellationToken cancellationToken) =>
        Places.WaitAsync(untilThereIsOne ? Timeout.InfiniteTimeSpan : AMoment, cancellationToken);

    public static void GiveBack() => Places.Release();
}
