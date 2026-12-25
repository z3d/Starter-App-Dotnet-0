namespace StarterApp.Tests.Conventions;

public class MutationScopeConventionTests
{
    [Fact]
    public void EveryPlaceDomainRulesLive_IsInTheMutationRunOrListedWithAReason()
    {
        var problems = Problems(DomainCode(TestPaths.RepoRoot), Named(TestPaths.RepoRoot), ModulesNotMutated.Reasons);

        Assert.True(problems.Count == 0,
            "The weekly mutation run (PROJECTS and MODULES in tests/mutation/run-mutation.sh) covers every project and module that holds domain rules; " +
            "a score for the shared kernel alone says nothing about them. One that cannot be measured yet is listed in ModulesNotMutated with the reason:\n" +
            string.Join("\n", problems));
    }

    [Fact]
    public void TheCheck_NamesCodeLeftOut_AWrongName_ABlankReasonAndAStaleEntry()
    {
        string[] code = ["Shared.csproj", "Claims", "Payments"];
        var none = new Dictionary<string, string>();

        Assert.Empty(Problems(code, code, none));
        Assert.Equal(["Payments: its rules are in no mutation run"], Problems(code, ["Shared.csproj", "Claims"], none));
        Assert.Empty(Problems(code, ["Shared.csproj", "Claims"], new Dictionary<string, string> { ["Payments"] = "Open: a tracker entry" }));
        Assert.Equal(["Payments: listed without a reason"], Problems(code, ["Shared.csproj", "Claims"], new Dictionary<string, string> { ["Payments"] = " " }));
        Assert.Equal(["Claim: named in run-mutation.sh, but no domain code has that name", "Claims: its rules are in no mutation run"], Problems(code, ["Shared.csproj", "Claim", "Payments"], none));
        Assert.Equal(["Claims: listed, but the run covers it or it is gone; remove the entry"], Problems(code, code, new Dictionary<string, string> { ["Claims"] = "Open: a tracker entry" }));
    }

    private static List<string> Problems(IReadOnlyCollection<string> code, IReadOnlyCollection<string> named, IReadOnlyDictionary<string, string> listed) =>
        code.Where(name => !named.Contains(name) && !listed.ContainsKey(name)).Select(name => $"{name}: its rules are in no mutation run")
            .Concat(named.Where(name => !code.Contains(name)).Select(name => $"{name}: named in run-mutation.sh, but no domain code has that name"))
            .Concat(listed.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => $"{entry.Key}: listed without a reason"))
            .Concat(listed.Keys.Where(name => named.Contains(name) || !code.Contains(name)).Select(name => $"{name}: listed, but the run covers it or it is gone; remove the entry"))
            .Order(StringComparer.Ordinal)
            .ToList();

    // The shared kernel and a Domain project by their project files, and a module by the folder that holds its Domain folder.
    private static List<string> DomainCode(string root) =>
        Directory.EnumerateDirectories(Path.Combine(root, "src"))
            .SelectMany(project => Directory.EnumerateFiles(project, "*.csproj").Select(Path.GetFileName)
                .Where(file => file!.EndsWith(".SharedKernel.csproj", StringComparison.Ordinal) || file.EndsWith(".Domain.csproj", StringComparison.Ordinal))
                .Concat(Modules(project)))
            .OfType<string>()
            .ToList();

    private static IEnumerable<string?> Modules(string project)
    {
        var modules = Path.Combine(project, "Modules");
        return Directory.Exists(modules)
            ? Directory.EnumerateDirectories(modules)
                .Where(module => Directory.Exists(Path.Combine(module, "Domain")) && Directory.EnumerateFiles(Path.Combine(module, "Domain"), "*.cs", SearchOption.AllDirectories).Any())
                .Select(Path.GetFileName)
            : [];
    }

    private static List<string> Named(string root)
    {
        var script = File.ReadAllText(Path.Combine(root, "tests", "mutation", "run-mutation.sh"));
        return new[] { "PROJECTS", "MODULES" }
            .SelectMany(name => Regex.Match(script, $@"^{name}=""\$\{{{name}-(?<names>[^}}]*)\}}""", RegexOptions.Multiline) is { Success: true } match
                ? match.Groups["names"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                : throw new InvalidOperationException($"run-mutation.sh no longer sets {name} the way this test reads it."))
            .ToList();
    }
}
