namespace StarterApp.Tests.Conventions;

// Domain code MutationScopeConventionTests lets the weekly mutation run leave out, each with why: a module by its name, a project by its file name, a calculation outside a Domain folder by its path from Modules/.
// A derived project owns this file; the template lists nothing. An entry the run now covers, or whose code is gone, fails the test.
internal static class ModulesNotMutated
{
    // An entry: ["Payments"] = "Open: docs/tracker/open/<entry>.md"
    public static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>();
}
