namespace StarterApp.ServiceDefaults.Payloads;

// Masking a body takes up to fifty times its size for a moment, and anybody may send many at once. So only so many large ones are masked at a time in the whole process. A small one costs little and never waits: no flood keeps an ordinary change waiting, or out of the archive.
internal static class MaskingPlaces
{
    public const int AtOnce = 8;
    public const int MayWait = 32;
    public const int Large = 64 * 1024;

    private static readonly SemaphoreSlim Places = new(AtOnce, AtOnce);
    private static int _waiting;

    public static int Waiting => Volatile.Read(ref _waiting);

    // False when there was no place: at once if too many wait already and this one may be refused, or after `longest`.
    public static async Task<bool> TakeAsync(bool mayBeRefused, TimeSpan longest, CancellationToken cancellationToken)
    {
        if (await Places.WaitAsync(TimeSpan.Zero, cancellationToken))
            return true;

        try
        {
            if (Interlocked.Increment(ref _waiting) > MayWait && mayBeRefused)
                return false;
            return await Places.WaitAsync(longest, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }
    }

    public static void GiveBack() => Places.Release();
}
