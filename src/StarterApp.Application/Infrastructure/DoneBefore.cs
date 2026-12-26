namespace StarterApp.Application.Infrastructure;

// Set by a handler that is asked again for a change it has made under the same Idempotency-Key: when it was made. The answer then says so, or a page would tell somebody that it was done now.
public sealed class DoneBefore
{
    public const string HeaderName = "Idempotency-Replayed";

    public DateTimeOffset? At { get; private set; }

    public void On(DateTimeOffset at) => At = at;
}
