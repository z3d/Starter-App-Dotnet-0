namespace StarterApp.Tests.Infrastructure.Outbound;

public static class Waits
{
    public static readonly TimeSpan Real = TimeSpan.FromSeconds(10);

    public static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Real;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Waited {Real} in real time for {what}.");
            await Task.Delay(1);
        }
    }

    public static async Task Finished(Task call, string what)
    {
        await Until(() => call.IsCompleted, what);
        await call;
    }

    public static async Task<T> Finished<T>(Task<T> call, string what)
    {
        await Until(() => call.IsCompleted, what);
        return await call;
    }
}
