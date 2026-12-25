namespace StarterApp.Tests.Conventions;

// Limits on time or money LimitConventionTests lets by without a property over the whole range, each with why: it is no rule of its own, or the property is open work and the reason names the tracker entry.
// A derived project owns this file; the template lists nothing. An entry whose limit a fuzz test now names, or is gone, fails the test.
internal static class LimitsNotFuzzed
{
    // An entry: ["Booking.GraceMinutes"] = "Open: docs/tracker/open/<entry>.md"
    public static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>();
}
