namespace StarterApp.Tests.Conventions;

// Text columns whose CHECK allows only some of their enum's names on purpose, each with why. A derived project owns this file; the template lists nothing.
internal static class EnumColumnsHeldNarrower
{
    // An entry: ["public.orders.status"] = "why the other names never reach it"
    public static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>();
}
