namespace StarterApp.Tests.Conventions;

public class AgentInstructionConventionTests : ConventionTestBase
{
    private const int RootBudgetBytes = 24_000;

    [Fact]
    public void RootInstructions_MustStayWithinTheAlwaysLoadedBudget()
    {
        var failures = new[] { "AGENTS.md", "CLAUDE.md" }
            .Select(name => Path.Combine(TestPaths.RepoRoot, name))
            .Where(File.Exists)
            .Select(file => (file, bytes: BudgetBytes(File.ReadAllBytes(file))))
            .Where(entry => entry.bytes > RootBudgetBytes)
            .Select(entry => $"{Path.GetFileName(entry.file)} is {entry.bytes} bytes")
            .ToList();

        Assert.True(failures.Count == 0,
            $"The root instruction file loads into every session and every subagent, so it stays under {RootBudgetBytes} bytes. " +
            "Move what matters in one area to a path-scoped file in .claude/rules/, and a procedure to a skill " +
            "(.claude/skills/skill-authoring). Over budget: " + string.Join(", ", failures));
    }

    [Fact]
    public void TheBudget_CountsTheSameBytes_WhateverLineEndingsTheCheckoutHas()
    {
        var unix = "# Title\n\nA line.\nAnother, with an é.\n";
        var windows = unix.Replace("\n", "\r\n", StringComparison.Ordinal);

        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(unix), BudgetBytes(System.Text.Encoding.UTF8.GetBytes(unix)));
        Assert.Equal(BudgetBytes(System.Text.Encoding.UTF8.GetBytes(unix)), BudgetBytes(System.Text.Encoding.UTF8.GetBytes(windows)));
    }

    [Fact]
    public void Rules_MustBeScopedToPaths()
    {
        var rulesRoot = Path.Combine(TestPaths.RepoRoot, ".claude", "rules");
        var unscoped = Directory.EnumerateFiles(rulesRoot, "*.md", SearchOption.AllDirectories)
            .Where(file => !HasPathsFrontmatter(File.ReadAllLines(file)))
            .Select(Path.GetFileName)
            .ToList();

        Assert.True(unscoped.Count == 0,
            "A rule file without `paths:` frontmatter loads at launch like the root file and escapes its budget. " +
            "Unscoped: " + string.Join(", ", unscoped));
    }

    // A glob left behind by a move stops its rule loading without a word.
    [Fact]
    public void RulePaths_MustEachMatchAFileInTheTree()
    {
        var rulesRoot = Path.Combine(TestPaths.RepoRoot, ".claude", "rules");
        var root = new DirectoryInfoWrapper(new DirectoryInfo(TestPaths.RepoRoot));
        var dead = new List<string>();
        foreach (var file in Directory.EnumerateFiles(rulesRoot, "*.md", SearchOption.AllDirectories))
        {
            foreach (var glob in PathGlobs(File.ReadAllLines(file)))
            {
                var matcher = new Matcher(StringComparison.Ordinal);
                matcher.AddInclude(glob);
                matcher.AddExcludePatterns(["**/bin/**", "**/obj/**", "**/node_modules/**", "**/dist/**"]);
                if (!matcher.Execute(root).HasMatches)
                    dead.Add($"{Path.GetFileName(file)}: {glob}");
            }
        }

        Assert.True(dead.Count == 0,
            "Each path glob in a rule file must match a file, or the rule never loads. Matches nothing: " + string.Join(", ", dead));
    }

    [Fact]
    public void RootInstructions_MustNotImportOtherFiles()
    {
        var agents = Path.Combine(TestPaths.RepoRoot, "AGENTS.md");
        var imports = File.ReadAllLines(agents)
            .Where(line => line.StartsWith('@'))
            .ToList();

        Assert.True(imports.Count == 0,
            "An @import loads with the file that imports it, so it costs the same as pasting the file in. " +
            "Name the file in backticks instead. Imports: " + string.Join(", ", imports));
    }

    // A Windows checkout turns every line ending into CRLF, and the file is committed with LF.
    private static int BudgetBytes(byte[] content) => content.Count(value => value != (byte)'\r');

    private static IEnumerable<string> PathGlobs(string[] lines)
    {
        if (lines.Length == 0 || lines[0].Trim() != "---")
            yield break;

        var inPaths = false;
        foreach (var line in lines.Skip(1).TakeWhile(line => line.Trim() != "---"))
        {
            if (line.StartsWith("paths:", StringComparison.Ordinal))
                inPaths = true;
            else if (inPaths && line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
                yield return line.TrimStart()[2..].Trim().Trim('"');
            else if (!line.StartsWith(' '))
                inPaths = false;
        }
    }

    private static bool HasPathsFrontmatter(string[] lines)
    {
        if (lines.Length == 0 || lines[0].Trim() != "---")
            return false;

        return lines.Skip(1)
            .TakeWhile(line => line.Trim() != "---")
            .Any(line => line.StartsWith("paths:", StringComparison.Ordinal));
    }
}
