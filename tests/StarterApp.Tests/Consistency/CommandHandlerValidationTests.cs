
namespace StarterApp.Tests.Consistency;

public class CommandHandlerValidationTests : CohortValidationTestBase<HandlerFingerprint>
{
    private readonly CommandHandlerCohort _cohort = new();

    protected override ICohortDefinition<HandlerFingerprint> Cohort => _cohort;
    protected override string ExemplarDocsFolder => "command-handlers";
    protected override string SourceTreeRelativePath => Path.Combine("src", "StarterApp.Application");
    protected override string SourceFileGlob => "*Command.cs";
    protected override string ExemplarNameSuffix => "CommandHandler";
    protected override string SourceFileNameToTypeName(string fileNameWithoutExtension) =>
        fileNameWithoutExtension + "Handler";

    protected override void AssertFingerprintIsValid(HandlerFingerprint fp)
    {
        Assert.True(fp.IlByteSize > 0, $"{fp.TypeName} has zero IL byte size");
        Assert.True(fp.ConstructorDependencyCount >= 1,
            $"{fp.TypeName} has no constructor dependencies (should at least have ApplicationDbContext)");
        Assert.True(fp.HasLogger,
            $"{fp.TypeName} should emit log diagnostics so handler execution is observable");
    }

    // Synthetic-fixture extraction tests: prove the fingerprint extractor reads real
    // structure from KNOWN inputs, so the advisory layer cannot silently degrade into
    // extracting zeros for everything (the vacuous-pass failure class). These replace the
    // deleted AST-shingle similarity facts: they pin the machinery, not cohort statistics.
    [Fact]
    public void Extraction_OnLeanSyntheticFixture_ReadsKnownStructure()
    {
        var fingerprint = _cohort.Extract(typeof(LeanSyntheticHandler));

        Assert.Equal(2, fingerprint.ConstructorDependencyCount);
        Assert.True(fingerprint.HasCacheInvalidator);
        Assert.False(fingerprint.HasTryCatch);
        Assert.Equal(0, fingerprint.PrivateMethodCount);
        Assert.Equal(0, fingerprint.EntityLoadCount);
        Assert.True(fingerprint.IlByteSize > 0);
    }

    [Fact]
    public void Extraction_OnBusySyntheticFixture_ReadsKnownStructure()
    {
        var fingerprint = _cohort.Extract(typeof(BusySyntheticHandler));

        Assert.Equal(1, fingerprint.ConstructorDependencyCount);
        Assert.False(fingerprint.HasCacheInvalidator);
        Assert.True(fingerprint.HasTryCatch);
        Assert.Equal(1, fingerprint.PrivateMethodCount);
    }

    // Matched by name, as the cohort matches it, so the fixture needs no caching in the application.
    private interface ICacheInvalidator
    {
        Task InvalidateAsync(int id, CancellationToken cancellationToken);
    }

    private sealed class LeanSyntheticHandler
    {
        private readonly ICacheInvalidator _cacheInvalidator;
        private readonly TimeProvider _time;

        public LeanSyntheticHandler(ICacheInvalidator cacheInvalidator, TimeProvider time)
        {
            _cacheInvalidator = cacheInvalidator;
            _time = time;
        }

        public Task HandleAsync(CancellationToken cancellationToken)
        {
            _ = _time.GetUtcNow();
            return _cacheInvalidator.InvalidateAsync(1, cancellationToken);
        }
    }

    private sealed class BusySyntheticHandler
    {
        private readonly TimeProvider _time;

        public BusySyntheticHandler(TimeProvider time)
        {
            _time = time;
        }

        public Task HandleAsync(CancellationToken cancellationToken)
        {
            try
            {
                return HelperAsync(cancellationToken);
            }
            catch (InvalidOperationException)
            {
                return Task.CompletedTask;
            }
        }

        private Task HelperAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = _time.GetUtcNow();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void CombinedScoring_ProducesRankedOutput()
    {
        var fingerprints = ExtractAll();

        var exemplars = GetExemplars(fingerprints);
        ICohortFingerprint[] all = fingerprints.ToArray<ICohortFingerprint>();
        ICohortFingerprint[] ex = exemplars.ToArray<ICohortFingerprint>();
        var structuralScores = ConsistencyScorer.ScoreAll(all, ex);

        Assert.Equal(all.Length, structuralScores.Count);
        Assert.True(structuralScores[0].Distance > 0);
    }

    [Fact]
    public void ExemplarAlignment_DocumentedDependencyCountsMatchCode()
    {
        var readmeText = File.ReadAllText(ExemplarReadmePath);
        var pattern = $@"\*\*`(\w+{ExemplarNameSuffix})\.cs`\*\*.*?(\d+)\s+dependenc";
        var matches = Regex.Matches(readmeText, pattern);

        Assert.True(matches.Count > 0,
            $"Could not parse any dependency counts from {ExemplarReadmePath}.");

        var fingerprints = ExtractAll().ToDictionary(f => f.TypeName);
        var violations = new List<string>();

        foreach (Match match in matches)
        {
            var name = match.Groups[1].Value;
            var documentedDeps = int.Parse(match.Groups[2].Value);

            if (!fingerprints.TryGetValue(name, out var fp))
            {
                violations.Add($"{name}: not found in extracted fingerprints");
                continue;
            }

            if (fp.ConstructorDependencyCount != documentedDeps)
                violations.Add($"{name}: README says {documentedDeps} dependencies, code has {fp.ConstructorDependencyCount}");
        }

        Assert.True(violations.Count == 0,
            $"Exemplar README drift:\n{string.Join("\n", violations)}");
    }

    private List<HandlerFingerprint> ExtractAll() =>
        _cohort.DiscoverTypes().Select(_cohort.Extract).ToList();

    private List<HandlerFingerprint> GetExemplars(List<HandlerFingerprint> all) =>
        all.Where(f => _cohort.ExemplarTypeNames.Contains(f.TypeName)).ToList();
}
