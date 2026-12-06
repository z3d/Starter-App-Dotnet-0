namespace StarterApp.Tests.Infrastructure.Outbound;

// Each wait ends when its event happens; Hung only decides how long a broken build takes to say so.
public static class Waits
{
    public static readonly TimeSpan Hung = TimeSpan.FromMinutes(2);

    public static async Task For(Task happened, Func<string> what)
    {
        using var giveUp = new CancellationTokenSource();
        if (await Task.WhenAny(happened, Task.Delay(Hung, giveUp.Token)) != happened)
            throw new TimeoutException($"Gave up after {Hung} in real time waiting for {what()}.");
        await giveUp.CancelAsync();
        await happened;
    }

    public static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Hung;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Gave up after {Hung} in real time waiting for {what}.");
            await Task.Delay(1);
        }
    }

    public static Task Finished(Task call, string what) => For(call, () => what);

    public static async Task<T> Finished<T>(Task<T> call, string what)
    {
        await For(call, () => what);
        return await call;
    }
}
