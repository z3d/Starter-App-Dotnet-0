using System.Diagnostics;

namespace StarterApp.Tests.Hooks;

// The script is the derivation skill mechanised; a step added to the skill and not to the script fails here.
public sealed class TrialDerivationScriptTests
{
    private static readonly string Script = Path.Combine(TestPaths.RepoRoot, "scripts", "derivation", "trial-derivation.sh");
    private static readonly string Skill = Path.Combine(TestPaths.RepoRoot, ".claude", "skills", "derivation", "SKILL.md");

    [Fact]
    public void TheScript_Exists_AndIsExecutable()
    {
        Assert.True(File.Exists(Script), $"{Script} is missing.");
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(Script).HasFlag(UnixFileMode.UserExecute), $"{Script} is not executable (git update-index --chmod=+x).");
    }

    [Fact]
    public void TheScript_NamesEveryStepOfTheSkillsOrderOfWork_InOrder()
    {
        var steps = SkillSteps();
        var script = File.ReadAllText(Script);
        var named = Regex.Matches(script, @"^step ""(?<name>[^""]+)""", RegexOptions.Multiline).Select(match => match.Groups["name"].Value).ToList();

        Assert.Equal(6, steps.Count);
        Assert.True(named.Count == steps.Count,
            $"The skill's order of work has {steps.Count} steps and the script names {named.Count}:\n  skill: {string.Join(" | ", steps)}\n  script: {string.Join(" | ", named)}");
        var mismatched = steps.Zip(named).Where(pair => !pair.Second.StartsWith(pair.First, StringComparison.Ordinal)).ToList();
        Assert.True(mismatched.Count == 0,
            "Each script step starts with the skill's step, in the skill's order:\n" + string.Join("\n", mismatched.Select(pair => $"  skill \"{pair.First}\", script \"{pair.Second}\"")));
    }

    [Fact]
    public void TheRecordedSteps_AreThere()
    {
        var recorded = Path.Combine(TestPaths.RepoRoot, "scripts", "derivation", "trial");
        foreach (var file in new[] { "1-first-module.patch", "2-prune.patch", "3-teaching-material.patch", "deleted.txt" })
            Assert.True(File.Exists(Path.Combine(recorded, file)) && new FileInfo(Path.Combine(recorded, file)).Length > 0, $"scripts/derivation/trial/{file} is missing or empty.");
    }

    [Fact]
    public void TheWorkflow_RunsTheScript_WithAPathFilterOnWhatADerivationReads()
    {
        var workflow = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "trial-derivation.yml"));

        Assert.Contains("run: scripts/derivation/trial-derivation.sh", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("--full", workflow, StringComparison.Ordinal);
        Assert.Contains("timeout-minutes:", workflow, StringComparison.Ordinal);
        foreach (var path in new[] { "'.claude/skills/**'", "'docs/DERIVATION-PRUNING.md'", "'tests/StarterApp.Tests/Conventions/**'", "'tests/StarterApp.Tests/SyntheticModules/**'", "'scripts/derivation/**'", "'src/**'" })
            Assert.Equal(2, workflow.Split("- " + path).Length - 1);
    }

    [Fact]
    public void TheScript_RefusesAScratchFolderInsideTheRepository()
    {
        if (OperatingSystem.IsWindows())
            return;

        var start = new ProcessStartInfo("bash", [Script, Path.Combine(TestPaths.RepoRoot, "trial-derivation-must-not-be-here")])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Assert.Equal(2, process.ExitCode);
        Assert.Contains("inside the repository", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(TestPaths.RepoRoot, "trial-derivation-must-not-be-here")));
    }

    private static List<string> SkillSteps()
    {
        var text = File.ReadAllText(Skill);
        var start = text.IndexOf("## Order of work", StringComparison.Ordinal);
        var end = text.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return Regex.Matches(text[start..end], @"^\d+\. \*\*(?<step>[^*]+)\*\*", RegexOptions.Multiline).Select(match => match.Groups["step"].Value).ToList();
    }
}
