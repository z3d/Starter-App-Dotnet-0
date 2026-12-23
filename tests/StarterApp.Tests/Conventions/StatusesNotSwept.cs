namespace StarterApp.Tests.Conventions;

// Statuses FinalStatusConventionTests lets by without IStatusTransitions, each with why: it has no final status, or its adoption is open work and the reason names the tracker entry.
// A derived project owns this file; the template lists nothing. An entry whose class now implements the rule, or is gone, fails the test.
internal static class StatusesNotSwept
{
    // An entry: ["StarterApp.Domain.Entities.Order.Status"] = "Open: docs/tracker/open/<entry>.md"
    public static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>();
}
