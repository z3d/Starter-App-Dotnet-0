namespace StarterApp.Tests.Conventions;

// POST routes that take no Idempotency-Key, each with what the same request sent twice comes to: a person presses again when an answer is lost.
// A derived project owns this file and lists its own. An entry whose route is gone, or takes the key, fails EveryPost_TakesAnIdempotencyKey_OrSaysWhatDoingItTwiceComesTo.
internal static class PostsWithoutAKey
{
    public static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["/api/auth/logout"] = "A session that has ended is ended.",
        ["/api/v1/assistant/turns"] = "It answers, and keeps nothing.",
        ["/api/v1/client-events"] = "One more line in the log.",
        ["/api/v1/customers"] = "Refused: an owner has one customer to an email address.",
        ["/api/v1/orders/{id:guid}/cancel"] = "Refused: a cancelled order is not cancelled again, so its stock goes back once.",
        ["/api/v1/products"] = "Two products alike, seen in the list and deleted; nobody is charged or owed anything by it.",
    };
}
