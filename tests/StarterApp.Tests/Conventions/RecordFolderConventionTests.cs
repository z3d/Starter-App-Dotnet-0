namespace StarterApp.Tests.Conventions;

public class RecordFolderConventionTests : ConventionTestBase
{
    private const int FrozenDecisionsHeadings = 48;
    private const int FrozenArchitectureReviewHeadings = 7;
    private const int FrozenDecisionsLines = 345;
    private const int FrozenArchitectureReviewLines = 187;

    private static readonly Regex EntryFileName = new(@"^\d{4}-\d{2}-\d{2}-[a-z0-9]+(-[a-z0-9]+)*\.md$", RegexOptions.Compiled);
    private static readonly Regex HeaderLine = new(@"^- \*\*(?<key>[^*]+):\*\*(?<value>.*)$", RegexOptions.Compiled);

    private static string DocsRoot => Path.Combine(TestPaths.RepoRoot, "docs");
    private static string DecisionsFolder => Path.Combine(DocsRoot, "decisions");
    private static string OpenFolder => Path.Combine(DocsRoot, "tracker", "open");
    private static string DoneFolder => Path.Combine(DocsRoot, "tracker", "done");

    [Fact]
    public void Decisions_MustBeNamedByDateAndTopicAndCarryTheirHeader()
    {
        var failures = new List<string>();
        var entries = Entries(DecisionsFolder).ToList();
        Assert.NotEmpty(entries);

        foreach (var file in entries)
        {
            var (title, header) = ReadEntry(file);
            failures.AddRange(NameFailures(file));
            if (title is null)
                failures.Add($"{Relative(file)}: the first line must be '# <title>'");
            failures.AddRange(DateFailures(file, header, "Date"));
            failures.AddRange(PresenceFailures(file, header, "Decided by"));

            var status = header.GetValueOrDefault("Status");
            if (status is null)
                failures.Add($"{Relative(file)}: missing '- **Status:**'");
            else if (status != "Accepted" && !status.StartsWith("Superseded by ", StringComparison.Ordinal))
                failures.Add($"{Relative(file)}: Status must be 'Accepted' or 'Superseded by <file name>', not '{status}'");
        }

        Assert.True(failures.Count == 0,
            "Each decision is docs/decisions/YYYY-MM-DD-short-topic.md with its header (docs/decisions/README.md):\n" + string.Join("\n", failures));
    }

    [Fact]
    public void TrackerEntries_MustBeNamedByDateAndTopicAndCarryTheirHeader()
    {
        var failures = new List<string>();

        foreach (var file in Entries(OpenFolder).Concat(Entries(DoneFolder)))
        {
            var (title, header) = ReadEntry(file);
            failures.AddRange(NameFailures(file));
            if (title is null)
                failures.Add($"{Relative(file)}: the first line must be '# <title>'");
            failures.AddRange(DateFailures(file, header, "Found"));
            failures.AddRange(PresenceFailures(file, header, "Who can move it", "Waits on"));
        }

        Assert.True(failures.Count == 0,
            "Each tracker entry is docs/tracker/{open,done}/YYYY-MM-DD-short-topic.md with its header (docs/tracker/README.md):\n" + string.Join("\n", failures));
    }

    [Fact]
    public void DoneTrackerEntries_MustSayWhenAndWhatWasWrong()
    {
        var failures = new List<string>();

        foreach (var file in Entries(DoneFolder))
        {
            var (_, header) = ReadEntry(file);
            failures.AddRange(DateFailures(file, header, "Done"));
            if (!File.ReadLines(file).Any(line => line.Trim() == "## What was wrong"))
                failures.Add($"{Relative(file)}: missing the '## What was wrong' paragraph");
        }

        Assert.True(failures.Count == 0,
            "A tracker entry moved to done/ gains '- **Done:** YYYY-MM-DD' and a '## What was wrong' paragraph:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void SupersededByAndReplaces_MustNameAFileThatExists()
    {
        var failures = new List<string>();

        foreach (var file in Entries(DecisionsFolder))
        {
            var (_, header) = ReadEntry(file);
            var references = new List<(string Key, string? Value)>
            {
                ("Replaces", header.GetValueOrDefault("Replaces")),
                ("Superseded by", header.GetValueOrDefault("Status") is { } status && status.StartsWith("Superseded by ", StringComparison.Ordinal)
                    ? status["Superseded by ".Length..]
                    : null)
            };

            foreach (var (key, value) in references.Where(reference => reference.Value is not null))
            {
                var named = value!.Trim().Split(' ', 2)[0].Trim('`');
                if (named.Length == 0 || !(File.Exists(Path.Combine(DecisionsFolder, named)) || File.Exists(Path.Combine(TestPaths.RepoRoot, named))))
                    failures.Add($"{Relative(file)}: '{key}' names '{named}', which is neither a file in docs/decisions/ nor a path from the repository root");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Theory]
    [InlineData("DECISIONS.md", FrozenDecisionsHeadings, FrozenDecisionsLines)]
    [InlineData("ARCHITECTURE_REVIEW.md", FrozenArchitectureReviewHeadings, FrozenArchitectureReviewLines)]
    public void FrozenFiles_MustNotGrow(string name, int frozenHeadings, int frozenLines)
    {
        var lines = File.ReadAllLines(Path.Combine(DocsRoot, name));
        var headings = lines.Count(line => line.StartsWith("## ", StringComparison.Ordinal));
        // Lines with text, not characters: a new entry of any shape adds a line, and a correction inside an old one does not.
        var written = lines.Count(line => !string.IsNullOrWhiteSpace(line));

        Assert.True(headings <= frozenHeadings && written <= frozenLines,
            $"docs/{name} is history as of 2026-12-01 and holds {frozenHeadings} '## ' sections and {frozenLines} lines with text; " +
            $"it now has {headings} and {written}. " +
            "A new decision is a file in docs/decisions/, a new tracker entry a file in docs/tracker/open/ (see their READMEs).");
    }

    private static IEnumerable<string> Entries(string folder)
        => Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder)
                .Where(file => Path.GetFileName(file) is not ("README.md" or ".gitkeep"))
                .Order(StringComparer.Ordinal)
            : [];

    private static (string? Title, Dictionary<string, string> Header) ReadEntry(string file)
    {
        var lines = File.ReadAllLines(file);
        var title = lines.Length > 0 && lines[0].StartsWith("# ", StringComparison.Ordinal) && lines[0].Length > 2 ? lines[0][2..].Trim() : null;
        var header = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in lines.Skip(1).SkipWhile(string.IsNullOrWhiteSpace).TakeWhile(line => line.StartsWith("- **", StringComparison.Ordinal)))
        {
            var match = HeaderLine.Match(line);
            if (match.Success)
                header[match.Groups["key"].Value.Trim()] = match.Groups["value"].Value.Trim();
        }

        return (title, header);
    }

    private static IEnumerable<string> NameFailures(string file)
    {
        var name = Path.GetFileName(file);
        if (!EntryFileName.IsMatch(name))
            yield return $"{Relative(file)}: the name must be YYYY-MM-DD-short-topic.md (lower case, hyphens, never a number)";
        else if (!DateOnly.TryParseExact(name[..10], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
            yield return $"{Relative(file)}: '{name[..10]}' is not a date";
    }

    private static IEnumerable<string> DateFailures(string file, Dictionary<string, string> header, string key)
    {
        if (!header.TryGetValue(key, out var value))
            yield return $"{Relative(file)}: missing '- **{key}:** YYYY-MM-DD'";
        else if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
            yield return $"{Relative(file)}: '{key}' must be YYYY-MM-DD, not '{value}'";
    }

    private static IEnumerable<string> PresenceFailures(string file, Dictionary<string, string> header, params string[] keys)
        => keys.Where(key => string.IsNullOrWhiteSpace(header.GetValueOrDefault(key)))
            .Select(key => $"{Relative(file)}: missing '- **{key}:**' or it is empty");

    private static string Relative(string file) => Path.GetRelativePath(TestPaths.RepoRoot, file);
}
