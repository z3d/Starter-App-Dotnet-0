namespace StarterApp.Tests.Conventions;

// The filters are read from ci.yml and the pre-commit hook and run over the tests xUnit itself discovers, with their traits and collections.
public partial class TestSplitConventionTests
{
    private const string FastStep = "ci.yml build job, Unit tests";
    private static readonly Type[] SharedFixtures = [typeof(Integration.ApiTestFixture), typeof(Integration.TestDatabaseFixture)];
    private static readonly Lazy<IReadOnlyList<DiscoveredTest>> Discovered = new(Discover);

    [GeneratedRegex(@"- name: Unit tests\s*\n(?:\s*#[^\n]*\n)*\s*run: dotnet test [^\n]*--filter ""([^""]+)""")]
    private static partial Regex CiFastFilter();

    [GeneratedRegex(@"dotnet test tests/StarterApp\.Tests/StarterApp\.Tests\.csproj --no-build --filter ""([^""]+)""")]
    private static partial Regex PreCommitFilter();

    [GeneratedRegex(@"- shard: ([\w-]+)\s*\n\s*filter: ""([^""]+)""")]
    private static partial Regex Shard();

    [GeneratedRegex(@"\G([A-Za-z][A-Za-z0-9.]*)(!=|!~|=|~)([^&|()]+)")]
    private static partial Regex Condition();

    [Fact]
    public void TheFastFilters_LeaveOutEveryTestOnTheSharedDatabaseOrWebHost()
    {
        var onTheSharedHost = Discovered.Value.Where(UsesASharedFixture).ToList();
        var failures = new List<string>();
        foreach (var (source, filter) in FastFilters())
        {
            var matches = Filter.Parse(filter);
            failures.AddRange(onTheSharedHost.Where(matches).Select(test => $"{source}: {test.ClassName}").Distinct());
        }

        Assert.True(onTheSharedHost.Count > 0, "No test uses ApiTestFixture or TestDatabaseFixture; the check would pass on nothing.");
        Assert.True(failures.Count == 0,
            "A test class on the shared database and web host (ApiTestFixture or TestDatabaseFixture: its collection, a class fixture or a constructor parameter) " +
            "carries [Trait(\"Category\", \"Integration\")], so the fast step leaves it to the integration shards:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EveryTest_RunsInTheFastStepOrInExactlyOneIntegrationShard()
    {
        var steps = new List<(string Name, Func<DiscoveredTest, bool> Matches)> { (FastStep, Filter.Parse(FastFilters()[0].Filter)) };
        steps.AddRange(Shards().Select(shard => ($"integration ({shard.Name})", Filter.Parse(shard.Filter))));

        var failures = Discovered.Value
            .Select(test => (test.ClassName, Steps: steps.Where(step => step.Matches(test)).Select(step => step.Name).ToList()))
            .Where(test => test.Steps.Count != 1)
            .Select(test => $"{test.ClassName}: {(test.Steps.Count == 0 ? "in no step" : string.Join(" and ", test.Steps))}")
            .Distinct()
            .ToList();

        Assert.True(Shards().Count > 0, "ci.yml's integration job has no shards.");
        Assert.True(failures.Count == 0, "Every test runs once in CI: in the build job's Unit tests or in exactly one integration shard of ci.yml:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void TheIntegrationShards_RunTheirOwnFilterOverTheTestProject_AndThePreCommitHookRunsTheFastStep()
    {
        var ci = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "ci.yml"));
        var filters = FastFilters();

        Assert.Contains("dotnet test tests/StarterApp.Tests/bin/Release/net10.0/StarterApp.Tests.dll --logger \"console;verbosity=normal\" --filter \"${{ matrix.filter }}\"", ci, StringComparison.Ordinal);
        Assert.Contains("tests/StarterApp.Tests/bin/Release/net10.0 ", File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "actions", "build-output", "build-output.sh")), StringComparison.Ordinal);
        Assert.Equal(filters[0].Filter, filters[1].Filter);
        Assert.Equal(Shards().Count, Shards().Select(shard => shard.Name).Distinct().Count());
    }

    [Fact]
    public void TheFilter_ReadsAsVsTestDoes()
    {
        var plain = new DiscoveredTest("A.B", "A.B.Method", typeof(object), null, new Dictionary<string, List<string>>());
        var tagged = plain with { Traits = new Dictionary<string, List<string>> { ["Category"] = ["Integration"] } };

        Assert.True(Filter.Parse("Category!=Integration")(plain));
        Assert.False(Filter.Parse("Category!=Integration")(tagged));
        Assert.True(Filter.Parse("Category=Integration&(FullyQualifiedName~A.C.|FullyQualifiedName~A.B.)")(tagged));
        Assert.False(Filter.Parse("Category=Integration&FullyQualifiedName!~A.B.")(tagged));
        Assert.Throws<FormatException>(() => Filter.Parse("Category=Integration&FullyQualifiedName~A.|FullyQualifiedName~B."));
        Assert.Throws<FormatException>(() => Filter.Parse("Category=Integration)"));
    }

    private static List<(string Source, string Filter)> FastFilters()
    {
        var ci = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "ci.yml"));
        var hook = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".claude", "hooks", "pre-commit.sh"));
        var fromCi = CiFastFilter().Match(ci);
        var fromHook = PreCommitFilter().Match(hook);

        Assert.True(fromCi.Success, "ci.yml's build job has no Unit tests step running dotnet test with a --filter.");
        Assert.True(fromHook.Success, ".claude/hooks/pre-commit.sh runs no dotnet test of the test project with a --filter.");
        return [(FastStep, fromCi.Groups[1].Value), (".claude/hooks/pre-commit.sh", fromHook.Groups[1].Value)];
    }

    private static List<(string Name, string Filter)> Shards()
    {
        var ci = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "ci.yml"));
        return Shard().Matches(ci).Select(match => (match.Groups[1].Value, match.Groups[2].Value)).ToList();
    }

    private static bool UsesASharedFixture(DiscoveredTest test)
    {
        static IEnumerable<Type> Fixtures(Type? type) => type is null
            ? []
            : type.GetInterfaces()
                .Where(contract => contract.IsGenericType && (contract.GetGenericTypeDefinition() == typeof(ICollectionFixture<>) || contract.GetGenericTypeDefinition() == typeof(IClassFixture<>)))
                .Select(contract => contract.GetGenericArguments()[0]);

        return Fixtures(test.CollectionDefinition)
            .Concat(Fixtures(test.Class))
            .Concat(test.Class.GetConstructors().SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.ParameterType))
            .Any(type => SharedFixtures.Any(fixture => fixture.IsAssignableFrom(type)));
    }

    private static IReadOnlyList<DiscoveredTest> Discover()
    {
        using var sink = new DiscoverySink();
        using var discoverer = new Xunit.Sdk.XunitTestFrameworkDiscoverer(Xunit.Sdk.Reflector.Wrap(typeof(TestSplitConventionTests).Assembly), new NoSourceInformation(), new Xunit.Sdk.NullMessageSink(), null);
        discoverer.Find(includeSourceInformation: false, sink, new DiscoveryOptions());
        if (!sink.Finished.Wait(TimeSpan.FromMinutes(2)))
            throw new TimeoutException("xUnit's discovery of the test assembly did not finish in two minutes.");

        return sink.TestCases.Select(testCase =>
        {
            var testClass = testCase.TestMethod.TestClass;
            return new DiscoveredTest(
                testClass.Class.Name,
                $"{testClass.Class.Name}.{testCase.TestMethod.Method.Name}",
                ((IReflectionTypeInfo)testClass.Class).Type,
                (testClass.TestCollection.CollectionDefinition as IReflectionTypeInfo)?.Type,
                testCase.Traits);
        }).ToList();
    }

    private sealed record DiscoveredTest(string ClassName, string FullyQualifiedName, Type Class, Type? CollectionDefinition, Dictionary<string, List<string>> Traits);

    // VSTest's filter grammar, as far as these filters use it; & and | mixed at one level are refused rather than left to precedence.
    private sealed class Filter(string text)
    {
        private int _at;

        public static Func<DiscoveredTest, bool> Parse(string text)
        {
            var filter = new Filter(text);
            var matches = filter.Expression();
            if (filter._at != text.Length)
                throw new FormatException($"Unexpected '{text[filter._at]}' at {filter._at} in '{text}'.");
            return matches;
        }

        private Func<DiscoveredTest, bool> Expression()
        {
            var terms = new List<Func<DiscoveredTest, bool>> { Term() };
            char? joiner = null;
            while (_at < text.Length && text[_at] is '&' or '|')
            {
                var next = text[_at++];
                if (joiner is not null && joiner != next)
                    throw new FormatException($"'{text}' mixes & and | without parentheses.");
                joiner = next;
                terms.Add(Term());
            }

            return joiner == '|' ? test => terms.Any(term => term(test)) : test => terms.All(term => term(test));
        }

        private Func<DiscoveredTest, bool> Term()
        {
            if (_at < text.Length && text[_at] == '(')
            {
                _at++;
                var inner = Expression();
                if (_at >= text.Length || text[_at] != ')')
                    throw new FormatException($"Unclosed '(' in '{text}'.");
                _at++;
                return inner;
            }

            var condition = Condition().Match(text, _at);
            if (!condition.Success)
                throw new FormatException($"No condition at {_at} in '{text}'.");
            _at += condition.Length;

            var (property, operation, value) = (condition.Groups[1].Value, condition.Groups[2].Value, condition.Groups[3].Value);
            return test =>
            {
                var values = property == "FullyQualifiedName"
                    ? [test.FullyQualifiedName]
                    : test.Traits.Where(trait => trait.Key.Equals(property, StringComparison.OrdinalIgnoreCase)).SelectMany(trait => trait.Value);
                var hit = values.Any(candidate => operation.EndsWith('~')
                    ? candidate.Contains(value, StringComparison.OrdinalIgnoreCase)
                    : candidate.Equals(value, StringComparison.OrdinalIgnoreCase));
                return operation.StartsWith('!') ? !hit : hit;
            };
        }
    }

    private sealed class DiscoverySink : Xunit.LongLivedMarshalByRefObject, IMessageSink, IDisposable
    {
        public System.Collections.Concurrent.ConcurrentQueue<ITestCase> TestCases { get; } = new();
        public ManualResetEventSlim Finished { get; } = new();

        public bool OnMessage(IMessageSinkMessage message)
        {
            if (message is ITestCaseDiscoveryMessage discovered)
                TestCases.Enqueue(discovered.TestCase);
            if (message is IDiscoveryCompleteMessage)
                Finished.Set();
            return true;
        }

        public void Dispose() => Finished.Dispose();
    }

    private sealed class DiscoveryOptions : ITestFrameworkDiscoveryOptions
    {
        private readonly Dictionary<string, object?> _values = new() { ["xunit.discovery.PreEnumerateTheories"] = false };

        public TValue GetValue<TValue>(string name) => _values.TryGetValue(name, out var value) && value is TValue typed ? typed : default!;

        public void SetValue<TValue>(string name, TValue value) => _values[name] = value;
    }

    private sealed class NoSourceInformation : Xunit.LongLivedMarshalByRefObject, ISourceInformationProvider
    {
        public ISourceInformation GetSourceInformation(ITestCase testCase) => new Xunit.Sdk.SourceInformation();

        public void Dispose()
        {
        }
    }
}
