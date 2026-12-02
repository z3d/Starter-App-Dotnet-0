using System.Collections.Concurrent;

namespace StarterApp.Tests.Infrastructure.Outbound;

// Stands in for the outside service: answers each attempt as scripted, or never, and records when each arrived.
public sealed class ScriptedEndpoint(WatchedClock clock, CancellationToken ending) : HttpMessageHandler
{
    private readonly ConcurrentQueue<Attempt> _attempts = new();

    public Func<int, HttpResponseMessage>? Answer { get; set; }

    public bool Unreachable { get; set; }

    public bool Stall { get; set; }

    public IReadOnlyList<Attempt> Attempts => [.. _attempts];

    public int Count => _attempts.Count;

    public async Task<Attempt> AttemptAsync(int number)
    {
        await Waits.Until(() => _attempts.Count >= number, $"attempt {number} to arrive (seen {_attempts.Count})");
        return Attempts[number - 1];
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var attempt = new Attempt(request.Method, clock.Elapsed, clock.ArmedCount, cancellationToken);
        _attempts.Enqueue(attempt);

        if (Stall)
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ending);
            await Task.Delay(Timeout.Infinite, either.Token);
        }

        if (Unreachable)
            throw new HttpRequestException("Connection refused (outbound.test:443)");

        return Answer?.Invoke(_attempts.Count) ?? new HttpResponseMessage(HttpStatusCode.OK);
    }

    public sealed record Attempt(HttpMethod Method, TimeSpan At, int ArmedBefore, CancellationToken Token);
}
