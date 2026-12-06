using System.Collections.Concurrent;

namespace StarterApp.Tests.Infrastructure.Outbound;

// Stands in for the outside service: answers each attempt as scripted, or never, and records when each arrived.
public sealed class ScriptedEndpoint(WatchedClock clock, string answerBody, CancellationToken ending) : HttpMessageHandler
{
    private readonly ConcurrentQueue<Attempt> _attempts = new();
    private readonly Lock _gate = new();
    private readonly List<(int Number, TaskCompletionSource Arrived)> _awaited = [];

    public Func<int, HttpResponseMessage>? Answer { get; set; }

    public bool Unreachable { get; set; }

    public bool Stall { get; set; }

    public IReadOnlyList<Attempt> Attempts => [.. _attempts];

    public int Count => _attempts.Count;

    public async Task<Attempt> AttemptAsync(int number)
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_attempts.Count >= number)
                arrived.SetResult();
            else
                _awaited.Add((number, arrived));
        }
        await Waits.For(arrived.Task, () => $"attempt {number} to arrive (seen {_attempts.Count})");
        return Attempts[number - 1];
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var attempt = new Attempt(request.Method, request.RequestUri, clock.Elapsed, clock.ArmedCount, cancellationToken);
        lock (_gate)
        {
            _attempts.Enqueue(attempt);
            foreach (var awaited in _awaited.Where(awaited => awaited.Number <= _attempts.Count).ToList())
            {
                awaited.Arrived.SetResult();
                _awaited.Remove(awaited);
            }
        }

        if (Stall)
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ending);
            await Task.Delay(Timeout.Infinite, either.Token);
        }

        if (Unreachable)
            throw new HttpRequestException("Connection refused (outbound.test:443)");

        return Answer?.Invoke(_attempts.Count)
            ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answerBody, System.Text.Encoding.UTF8, "application/json") };
    }

    public sealed record Attempt(HttpMethod Method, Uri? Uri, TimeSpan At, int ArmedBefore, CancellationToken Token);
}
