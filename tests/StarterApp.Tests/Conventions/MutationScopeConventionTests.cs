namespace StarterApp.Tests.Conventions;

public class MutationScopeConventionTests
{
    [Fact]
    public void EveryPlaceDomainRulesLive_IsInTheMutationRunOrListedWithAReason()
    {
        var problems = Problems(DomainCode(TestPaths.RepoRoot), Named(TestPaths.RepoRoot), ModulesNotMutated.Reasons);

        Assert.True(problems.Count == 0,
            "The weekly mutation run (PROJECTS, MODULES and CALCULATIONS in tests/mutation/run-mutation.sh) covers every project and module that holds domain rules, and every file of a module that rounds an amount outside its Domain folder; " +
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

    [Fact]
    public void TheWorkflowsParts_AreEveryNameTheScriptHas_EachOnce()
    {
        var workflow = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "mutation.yml"));
        var parts = Regex.Matches(workflow, """^\s+(?:projects|modules|calculations): "?(?<names>[^"\r\n]*)"?\s*$""", RegexOptions.Multiline)
            .SelectMany(match => match.Groups["names"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        Assert.Equal(Named(TestPaths.RepoRoot).Order(StringComparer.Ordinal), parts.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EachPart_HasANameOfItsOwn_AndHandsTheScriptAllThreeOfItsLists()
    {
        var workflow = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "mutation.yml"));
        var parts = Regex.Matches(workflow, """^ +- name: (?<name>[\w-]+)\s+projects: (?<projects>.*)\s+modules: (?<modules>.*)\s+calculations: (?<calculations>.*)$""", RegexOptions.Multiline);

        Assert.NotEmpty(parts);
        Assert.Equal(Regex.Count(workflow, @"^\s+projects:", RegexOptions.Multiline), parts.Count);
        Assert.Equal(parts.Count, parts.Select(part => part.Groups["name"].Value).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(parts, part => Assert.NotEqual("", string.Concat(new[] { "projects", "modules", "calculations" }.Select(list => part.Groups[list].Value.Trim().Trim('"')))));
        Assert.All(new[] { "PROJECTS", "MODULES", "CALCULATIONS" }, list => Assert.Single(Regex.Matches(workflow, $$"""^ +{{list}}: \$\{\{ matrix\.{{list.ToLowerInvariant()}} \}\}\r?$""", RegexOptions.Multiline)));
        Assert.DoesNotMatch(new Regex(@"^\s+exclude:", RegexOptions.Multiline), workflow);
    }

    [Fact]
    public void EveryPartOfTheRun_IsScoredByTheTestsOfEveryModule()
    {
        var script = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "tests", "mutation", "run-mutation.sh"));

        Assert.Equal(
            Names(script, "MODULES").Concat(Names(script, "CALCULATIONS").Select(file => file.Split('/')[0])).Distinct().Order(StringComparer.Ordinal),
            Names(script, "TESTS_OF").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AModulesFileThatRoundsAnAmount_OutsideItsDomainFolder_IsAPlaceOfItsOwn()
    {
        var root = Directory.CreateTempSubdirectory("mutation-scope-tests-").FullName;
        try
        {
            foreach (var (file, code) in new[]
            {
                ("Claims/Domain/Claim.cs", "decimal.Round(a, 2)"), ("Claims/Contracts/ShareOfClaim.cs", "return decimal.Round(a / b, 2, MidpointRounding.AwayFromZero);"),
                ("Claims/Application/Queries/Totals.cs", "Math.Round(total, 2)"), ("Claims/Application/ClaimReads.cs", "Round(a)"), ("Reports/Application/Shares.cs", "decimal.Round(a, 2)"),
            })
            {
                var path = Path.Combine(root, "src", "Any.Application", "Modules", file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, code);
            }

            Assert.Equal(["Claims", "Claims/Application/Queries/Totals.cs", "Claims/Contracts/ShareOfClaim.cs", "Reports/Application/Shares.cs"], DomainCode(root).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static List<string> Problems(IReadOnlyCollection<string> code, IReadOnlyCollection<string> named, IReadOnlyDictionary<string, string> listed) =>
        code.Where(name => !named.Contains(name) && !listed.ContainsKey(name)).Select(name => $"{name}: its rules are in no mutation run")
            .Concat(named.Where(name => !code.Contains(name)).Select(name => $"{name}: named in run-mutation.sh, but no domain code has that name"))
            .Concat(listed.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => $"{entry.Key}: listed without a reason"))
            .Concat(listed.Keys.Where(name => named.Contains(name) || !code.Contains(name)).Select(name => $"{name}: listed, but the run covers it or it is gone; remove the entry"))
            .Order(StringComparer.Ordinal)
            .ToList();

    // The shared kernel and a Domain project by their project files, a module by the folder that holds its Domain folder, and a calculation elsewhere in a module by its path.
    private static List<string> DomainCode(string root) =>
        Directory.EnumerateDirectories(Path.Combine(root, "src"))
            .SelectMany(project => Directory.EnumerateFiles(project, "*.csproj").Select(Path.GetFileName)
                .Where(file => file!.EndsWith(".SharedKernel.csproj", StringComparison.Ordinal) || file.EndsWith(".Domain.csproj", StringComparison.Ordinal))
                .Concat(Modules(project))
                .Concat(Calculations(project)))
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

    private static IEnumerable<string?> Calculations(string project)
    {
        var modules = Path.Combine(project, "Modules");
        return Directory.Exists(modules)
            ? Directory.EnumerateFiles(modules, "*.cs", SearchOption.AllDirectories)
                .Select(file => (Path: Path.GetRelativePath(modules, file).Replace('\\', '/'), File: file))
                .Where(entry => entry.Path.Split('/') is [_, not "Domain", _, ..] && Regex.IsMatch(File.ReadAllText(entry.File), @"\b(?:decimal|Math)\.Round\("))
                .Select(entry => entry.Path)
            : [];
    }

    private static List<string> Named(string root)
    {
        var script = File.ReadAllText(Path.Combine(root, "tests", "mutation", "run-mutation.sh"));
        return [.. Names(script, "PROJECTS"), .. Names(script, "MODULES"), .. Names(script, "CALCULATIONS")];
    }

    private static string[] Names(string script, string variable) =>
        Regex.Match(script, $@"^{variable}=""\$\{{{variable}-(?<names>[^}}]*)\}}""", RegexOptions.Multiline) is { Success: true } match
            ? match.Groups["names"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : throw new InvalidOperationException($"run-mutation.sh no longer sets {variable} the way this test reads it.");
}
