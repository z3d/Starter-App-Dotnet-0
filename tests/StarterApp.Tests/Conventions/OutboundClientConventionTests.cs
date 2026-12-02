namespace StarterApp.Tests.Conventions;

public partial class OutboundClientConventionTests : ConventionTestBase
{
    private const string NameConstant = "HttpClientName";
    private const string RegistrationFile = "src/StarterApp.Application/Infrastructure/Upstream/OutboundHttpClientExtensions.cs";

    // CreateClient only on something named a factory: PayloadArchiveConfiguration.CreateClient builds a blob client, not an HttpClient.
    [GeneratedRegex(@"(?:\bAddOutboundHttpClient\s*\(\s*(?<argument>[^,)]*)|[Ff]actory[<>()\w]*\.CreateClient\s*\((?<argument>[^)]*)\))")]
    private static partial Regex ClientUse();

    [GeneratedRegex(@"\bAddHttpClient\b[^;]*")]
    private static partial Regex DirectRegistration();

    [Fact]
    public void EveryOutboundClient_IsNamedByAConstant_AndNoTwoShareAName()
    {
        var failures = DuplicateNames(DeclaredNames()).ToList();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            failures.AddRange(UnnamedUses(Path.GetRelativePath(TestPaths.RepoRoot, file), File.ReadAllText(file)));
        }

        Assert.True(failures.Count == 0,
            "Each outside service gets its own named HttpClient and pipeline: it is registered through AddOutboundHttpClient, never AddHttpClient, " +
            "which with CreateClient takes a type's HttpClientName constant, " +
            "and no two constants hold the same name (docs/decisions/2026-12-02-outbound-clients-one-per-service-with-their-tests.md):\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EveryOutboundClient_HasItsCaseInTheOutboundTests()
    {
        var declared = DeclaredNames().Select(name => name.Value).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(declared);

        var untested = declared.Where(name => !Infrastructure.Outbound.OutboundHost.Clients.ContainsKey(name)).Order(StringComparer.Ordinal).ToList();
        var stale = Infrastructure.Outbound.OutboundHost.Clients.Keys.Where(name => !declared.Contains(name)).Order(StringComparer.Ordinal).ToList();

        Assert.True(untested.Count == 0 && stale.Count == 0,
            "OutboundHost.Clients must list every outbound client by its HttpClientName, with the production call that goes through it, " +
            "so OutboundClientIsolationTests and OutboundClientResilienceTests cover it. " +
            $"Missing: {string.Join(", ", untested)}. No longer declared: {string.Join(", ", stale)}.");
    }

    [Fact]
    public void TheChecks_SeeAnUnnamedClient_AndASharedName()
    {
        Assert.Empty(UnnamedUses("Good.cs", "services.AddOutboundHttpClient(PartnerClient.HttpClientName, options => { });\nfactory.CreateClient(HttpClientName);"));
        Assert.Empty(UnnamedUses(RegistrationFile, "var builder = services.AddHttpClient(name);"));
        Assert.Single(UnnamedUses("Literal.cs", "services.AddOutboundHttpClient(\"partner\", options => { });"));
        Assert.Single(UnnamedUses("Direct.cs", "services.AddHttpClient(PartnerClient.HttpClientName);"));
        Assert.Single(UnnamedUses("Typed.cs", "services.AddHttpClient<PartnerClient>();"));
        Assert.Single(UnnamedUses("Default.cs", "_httpClientFactory.CreateClient();"));
        Assert.Single(UnnamedUses("Resolved.cs", "provider.GetRequiredService<IHttpClientFactory>().CreateClient(\"partner\");"));
        Assert.Empty(UnnamedUses("Blob.cs", "PayloadArchiveConfiguration.CreateClient(options, configuration);"));
        Assert.Single(DuplicateNames([new("PartnerClient", "partner"), new("OtherPartnerClient", "partner"), new("ThirdClient", "third")]));
    }

    private static IEnumerable<string> UnnamedUses(string path, string text) =>
        path.Replace('\\', '/') == RegistrationFile
            ? []
            : ClientUse().Matches(text)
                .Where(use => !use.Groups["argument"].Value.Trim().EndsWith(NameConstant, StringComparison.Ordinal))
                .Select(use => $"{path}: '{use.Value}' does not name its client by a HttpClientName constant")
                .Concat(DirectRegistration().Matches(text).Select(use => $"{path}: '{use.Value}' registers a client without its own pipeline; use AddOutboundHttpClient"));

    private static IEnumerable<string> DuplicateNames(IEnumerable<DeclaredName> names) =>
        names.GroupBy(name => name.Value, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"'{group.Key}' is the HttpClientName of {string.Join(" and ", group.Select(name => name.Type))}");

    private static List<DeclaredName> DeclaredNames() =>
        CoreProductionAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Select(type => (Type: type, Field: type.GetField(NameConstant, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)))
            .Where(pair => pair.Field is { IsLiteral: true } && pair.Field.FieldType == typeof(string))
            .Select(pair => new DeclaredName(pair.Type.FullName!, (string)pair.Field!.GetRawConstantValue()!))
            .ToList();

    private sealed record DeclaredName(string Type, string Value);
}
