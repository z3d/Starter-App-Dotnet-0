namespace StarterApp.Tests.Conventions;

// Scripts that change rows by what is in a forced table and are right as they are, each with the reason: the table was empty on every server when the script ran, say, or the fault was found after it had run everywhere and a later script made it good.
// A derived project owns this file and lists its own: ["0170_Expand_X.sql", "billing.debits"] = "why". An entry without a reason, or that no script needs, fails ForcedRowPolicyConventionTests.
internal static class ForcedRowPolicyExemptions
{
    public static readonly IReadOnlyDictionary<(string Script, string Table), string> Reasons = new Dictionary<(string Script, string Table), string>();
}
