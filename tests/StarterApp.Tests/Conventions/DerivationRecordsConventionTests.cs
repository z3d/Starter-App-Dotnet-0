namespace StarterApp.Tests.Conventions;

public class DerivationRecordsConventionTests
{
    private const string Skill = ".claude/skills/derivation/SKILL.md";

    // === The rename is complete ===

    // History that is never rewritten, so it keeps the template's name: a file, or a folder ending in '/', with the reason. A derived project adds its own.
    internal static readonly Dictionary<string, string> FrozenHistory = new(StringComparer.Ordinal)
    {
        ["docs/DECISIONS.md"] = "the decisions made before 2026-12-01, frozen",
        ["docs/ARCHITECTURE_REVIEW.md"] = "the tracker and reviews before 2026-12-01, frozen",
        ["docs/reviews/"] = "dated review records, each true on its date",
        ["docs/tracker/done/"] = "closed tracker entries, each true when it closed",
    };

    // A path that must keep the template's name, with the reason; empty while every database of the project ran renamed scripts.
    internal static readonly Dictionary<string, string> KeepsTheTemplateName = new(StringComparer.Ordinal);

    internal static List<string> RenameLeftovers(string repoRoot, IEnumerable<string> trackedFiles, string templateName) => trackedFiles
        .Select(path => path.Replace('\\', '/'))
        .Where(path => !FrozenHistory.Keys.Any(frozen => frozen.EndsWith('/') ? path.StartsWith(frozen, StringComparison.Ordinal) : path == frozen))
        .Where(path => !KeepsTheTemplateName.ContainsKey(path))
        .Where(path => File.Exists(Path.Combine(repoRoot, path)))
        .Where(path => path.Contains(templateName, StringComparison.OrdinalIgnoreCase) ||
                       File.ReadAllText(Path.Combine(repoRoot, path)).Contains(templateName, StringComparison.OrdinalIgnoreCase))
        .Order(StringComparer.Ordinal)
        .ToList();

    private static List<string> TrackedFiles(string repoRoot)
    {
        using var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["-C", repoRoot, "ls-files", "-z"])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    [RenamedProjectFact]
    public void DerivedProject_KeepsNoTemplateNameOutsideFrozenHistory()
    {
        var leftovers = RenameLeftovers(TestPaths.RepoRoot, TrackedFiles(TestPaths.RepoRoot), RenamedProjectFactAttribute.TemplateName);

        Assert.True(leftovers.Count == 0,
            $"These tracked files still name the template ({RenamedProjectFactAttribute.TemplateName}, any case) in their path or text. " +
            $"Rename them to the project's name, list one in KeepsTheTemplateName with its reason, or list a frozen history file or folder of the project's own in FrozenHistory with its reason ({Skill}):\n" +
            string.Join("\n", leftovers));
    }

    [Fact]
    public void TheRenameRule_BitesOnASyntheticTree()
    {
        var template = RenamedProjectFactAttribute.TemplateName;
        var root = Directory.CreateTempSubdirectory("derivation-").FullName;
        try
        {
            var files = new Dictionary<string, string>
            {
                ["src/Derived.Api/Program.cs"] = "namespace Derived.Api;",
                ["docs/DECISIONS.md"] = $"Once called {template}.",
                ["docs/tracker/done/2026-12-01-x.md"] = $"src/{template}.Api",
                ["scripts/grant.sh"] = $"GRANT x TO {template.ToLowerInvariant()}_app",
                ["README.md"] = $"{template.ToUpperInvariant()}_ASPIRE_TESTS=true",
                [$"src/{template}.Domain/Empty.cs"] = "",
            };
            foreach (var (path, text) in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
                File.WriteAllText(Path.Combine(root, path), text);
            }

            Assert.Equal(["README.md", "scripts/grant.sh", $"src/{template}.Domain/Empty.cs"], RenameLeftovers(root, files.Keys, template));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // === The template commit is recorded ===

    internal const string TemplateCommitFile = "docs/template-commit.txt";

    private static readonly Regex TemplateCommitLine = new(@"^(derived-from|last-taken): [0-9a-f]{7,40}$", RegexOptions.CultureInvariant);

    internal static List<string> TemplateCommitProblems(string repoRoot)
    {
        var path = Path.Combine(repoRoot, TemplateCommitFile);
        if (!File.Exists(path))
            return [$"{TemplateCommitFile} is missing"];

        var lines = File.ReadAllLines(path).Where(line => line.Length > 0).ToList();
        var problems = new[] { "derived-from", "last-taken" }
            .Where(key => lines.Count(line => line.StartsWith(key + ":", StringComparison.Ordinal) && TemplateCommitLine.IsMatch(line)) != 1)
            .Where(key => key != "derived-from" || !lines.Contains(UnknownDerivedFrom, StringComparer.Ordinal))
            .Select(key => $"{TemplateCommitFile} needs one line '{key}: <template commit hash>'")
            .ToList();

        var unknown = lines.Count(line => line == UnknownDerivedFrom);
        var reasons = lines.Count(line => UnknownReasonLine.IsMatch(line));
        if (unknown > 1 || (unknown == 1 && lines.Any(line => line.StartsWith("derived-from:", StringComparison.Ordinal) && line != UnknownDerivedFrom)))
            problems.Add($"{TemplateCommitFile} needs one derived-from line");
        else if (unknown == 1 && reasons != 1)
            problems.Add($"{TemplateCommitFile} says '{UnknownDerivedFrom}', so it needs one line 'unknown-because: <why the commit cannot be found>'");
        else if (unknown == 0 && lines.Any(line => line.StartsWith("unknown-because:", StringComparison.Ordinal)))
            problems.Add($"{TemplateCommitFile} gives a reason for an unknown derived-from, but names the commit");

        return problems;
    }

    // Only for a project derived before the record existed, whose own history cannot name the commit; the reason says where it looked.
    private const string UnknownDerivedFrom = "derived-from: unknown";

    private static readonly Regex UnknownReasonLine = new(@"^unknown-because: \S.{9,}$", RegexOptions.CultureInvariant);

    [RenamedProjectFact]
    public void DerivedProject_RecordsTheTemplateCommits()
    {
        var problems = TemplateCommitProblems(TestPaths.RepoRoot);

        Assert.True(problems.Count == 0,
            "A derived project records the template commit it was derived from and the last one it took, so the next sync " +
            $"knows where to start ({Skill}):\n" + string.Join("\n", problems));
    }

    [Fact]
    public void TheTemplateCommitRule_BitesOnASyntheticTree()
    {
        var root = Directory.CreateTempSubdirectory("derivation-").FullName;
        try
        {
            Assert.Equal([$"{TemplateCommitFile} is missing"], TemplateCommitProblems(root));

            Directory.CreateDirectory(Path.Combine(root, "docs"));
            File.WriteAllText(Path.Combine(root, TemplateCommitFile), "derived-from: 0a1fa91\nlast-taken: main\n");
            Assert.Equal([$"{TemplateCommitFile} needs one line 'last-taken: <template commit hash>'"], TemplateCommitProblems(root));

            File.WriteAllText(Path.Combine(root, TemplateCommitFile), "derived-from: 0a1fa91\nlast-taken: 5db02f5\n");
            Assert.Empty(TemplateCommitProblems(root));

            File.WriteAllText(Path.Combine(root, TemplateCommitFile), "derived-from: unknown\nlast-taken: 5db02f5\n");
            Assert.Equal([$"{TemplateCommitFile} says 'derived-from: unknown', so it needs one line 'unknown-because: <why the commit cannot be found>'"], TemplateCommitProblems(root));

            File.WriteAllText(Path.Combine(root, TemplateCommitFile), "derived-from: unknown\nunknown-because: lost\nlast-taken: 5db02f5\n");
            Assert.Equal([$"{TemplateCommitFile} says 'derived-from: unknown', so it needs one line 'unknown-because: <why the commit cannot be found>'"], TemplateCommitProblems(root));

            File.WriteAllText(Path.Combine(root, TemplateCommitFile), "derived-from: Unknown\nunknown-because: copied as files with no history and no derivation record\nlast-taken: 5db02f5\n");
            Assert.Equal(
                [$"{TemplateCommitFile} needs one line 'derived-from: <template commit hash>'", $"{TemplateCommitFile} gives a reason for an unknown derived-from, but names the commit"],
                TemplateCommitProblems(root));

            File.WriteAllText(Path.Combine(root, TemplateCommitFile), "derived-from: unknown\nunknown-because: copied as files with no history and no derivation record\nlast-taken: unknown\n");
            Assert.Equal([$"{TemplateCommitFile} needs one line 'last-taken: <template commit hash>'"], TemplateCommitProblems(root));

            File.WriteAllText(Path.Combine(root, TemplateCommitFile), "derived-from: unknown\nunknown-because: copied as files with no history and no derivation record\nlast-taken: 5db02f5\n");
            Assert.Empty(TemplateCommitProblems(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // === A person settles what only a person can ===

    internal static readonly string[] PersonDecisionEndings =
        ["-identity-provider.md", "-secret-store.md", "-payload-archive.md", "-session-storage.md"];

    internal static List<string> PersonDecisionProblems(string decisionsFolder)
    {
        var files = Directory.Exists(decisionsFolder) ? Directory.GetFiles(decisionsFolder, "*.md") : [];
        var problems = new List<string>();

        foreach (var ending in PersonDecisionEndings)
        {
            var matches = files.Where(file => file.EndsWith(ending, StringComparison.Ordinal)).ToList();
            if (matches.Count == 0)
            {
                problems.Add($"no docs/decisions/YYYY-MM-DD{ending}");
                continue;
            }

            foreach (var file in matches)
            {
                var decidedBy = File.ReadLines(file).FirstOrDefault(line => line.StartsWith("- **Decided by:**", StringComparison.Ordinal));
                if (decidedBy is null || decidedBy.Contains("delegated", StringComparison.OrdinalIgnoreCase))
                    problems.Add($"docs/decisions/{Path.GetFileName(file)} must name the person who decided, not a delegate");
            }
        }

        return problems;
    }

    [DerivedProjectFact]
    public void DerivedProject_WithAModule_RecordsThePersonsDecisions()
    {
        var problems = PersonDecisionProblems(Path.Combine(TestPaths.RepoRoot, "docs", "decisions"));

        Assert.True(problems.Count == 0,
            "The identity provider, the secret store, the payload archive and session storage are a person's decisions. Put " +
            $"each question to the person and record the answer ({Skill}):\n" + string.Join("\n", problems));
    }

    [Fact]
    public void ThePersonDecisionRule_BitesOnASyntheticTree()
    {
        var root = Directory.CreateTempSubdirectory("derivation-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "2026-12-11-identity-provider.md"), "# Entra ID\n\n- **Decided by:** the owner\n");
            File.WriteAllText(Path.Combine(root, "2026-12-11-secret-store.md"), "# Key Vault\n\n- **Decided by:** delegated to the agent\n");

            Assert.Equal(
                [
                    "docs/decisions/2026-12-11-secret-store.md must name the person who decided, not a delegate",
                    "no docs/decisions/YYYY-MM-DD-payload-archive.md",
                    "no docs/decisions/YYYY-MM-DD-session-storage.md",
                ],
                PersonDecisionProblems(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class RenamedProjectFactAttribute : FactAttribute
{
    // Built in two parts so the derivation's find-and-replace cannot rename it.
    public static readonly string TemplateName = "Starter" + "App";

    public RenamedProjectFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (typeof(StarterApp.Application.IApplicationMarker).Assembly.GetName().Name!.Split('.')[0] == TemplateName)
            Skip = "Not applicable in the template: this is the template, so there is no rename to check and no template commit to record (.claude/skills/derivation/SKILL.md).";
    }
}
