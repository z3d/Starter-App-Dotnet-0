namespace StarterApp.Tests.Conventions;

// A workflow step that names a script by its path runs it only when git records the script as executable: without that bit the step ends
// with "Permission denied" before the script's first line, and git leaves out a hook that lacks it. Read from git, so it holds on Windows too.
public partial class ScriptModeConventionTests
{
    private const string Executable = "100755";

    [GeneratedRegex(@"^(?<indent>\s*)(?<dash>- )?run:\s*(?<inline>.*)$")]
    private static partial Regex RunKey();

    // The first word of a command, after any NAME=value and shell keyword, when it is a path.
    [GeneratedRegex(@"(?:^|[|;&(])\s*(?:\w+=\S*\s+)*(?:(?:if|then|else|do|exec|sudo|time|!)\s+)*[""']?(?:\./)?(?<path>[\w.@-]+(?:/[\w.@-]+)+)(?=[""'\s;|&)]|$)")]
    private static partial Regex CommandPath();

    [Fact]
    public void EveryScriptAWorkflowRunsByPath_IsExecutableInGit()
    {
        var modes = TrackedModes();
        var called = Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, ".github"), "*.y*ml", SearchOption.AllDirectories)
            .SelectMany(file => PathsRun(File.ReadAllText(file)).Select(path => (File: Path.GetRelativePath(TestPaths.RepoRoot, file).Replace('\\', '/'), Path: path)))
            .Where(call => modes.ContainsKey(call.Path))
            .Distinct()
            .ToList();
        Assert.True(called.Count > 0, "No workflow runs a tracked script by its path; the check would pass on nothing.");

        var failures = called.Where(call => modes[call.Path] != Executable).Select(call => $"{call.File} runs {call.Path} ({modes[call.Path]})").ToList();

        Assert.True(failures.Count == 0,
            "A script a workflow runs by its path is executable in git, or the step ends with \"Permission denied\" (exit 126) and checks nothing. " +
            "Fix it with 'git update-index --chmod=+x <path>':\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EveryGitHook_IsExecutableInGit()
    {
        var hooks = TrackedModes().Where(file => file.Key.StartsWith(".githooks/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(hooks);

        var failures = hooks.Where(hook => hook.Value != Executable).Select(hook => $"{hook.Key} ({hook.Value})").ToList();

        Assert.True(failures.Count == 0,
            "Git skips a hook that is not executable, so the push goes out unchecked. Fix it with 'git update-index --chmod=+x <path>':\n" + string.Join("\n", failures));
    }

    [Theory]
    [InlineData("    - name: Scan\n      run: scan/run.sh\n      env:\n        LEVEL: High", "scan/run.sh")]
    [InlineData("    - run: ./scan/run.sh --all", "scan/run.sh")]
    [InlineData("      run: scan/run.sh | tee out.txt", "scan/run.sh")]
    [InlineData("      run: |\n        set -e\n        LEVEL=High scan/run.sh\n      env:\n        A: b", "scan/run.sh")]
    [InlineData("      run: |\n        echo start && \"scan/run.sh\"", "scan/run.sh")]
    [InlineData("      run: |\n        if ! scan/run.sh; then exit 1; fi", "scan/run.sh")]
    [InlineData("      run: >\n        FIRST=1\n        scan/run.sh", "scan/run.sh")]
    [InlineData("      run: bash scan/run.sh")]
    [InlineData("      run: |\n        source scan/run.sh\n        # scan/run.sh")]
    [InlineData("      run: |\n        cat \\\n          scan/run.sh")]
    [InlineData("      run: >\n        cat\n        scan/run.sh")]
    [InlineData("      with:\n        path: |\n          scan/run.sh")]
    [InlineData("      run: echo done\n      with:\n        path: |\n          scan/run.sh")]
    public void TheCheck_SeesAScriptRunByItsPath_AndNoOther(string workflow, params string[] expected) =>
        Assert.Equal(expected, PathsRun(workflow));

    private static List<string> PathsRun(string workflow)
    {
        var paths = new List<string>();
        var lines = workflow.ReplaceLineEndings("\n").Split('\n');
        for (var number = 0; number < lines.Length; number++)
        {
            if (RunKey().Match(lines[number]) is not { Success: true } run)
                continue;

            var keyIndent = run.Groups["indent"].Length + run.Groups["dash"].Length;
            var block = new List<string>();
            while (number + 1 < lines.Length && (string.IsNullOrWhiteSpace(lines[number + 1]) || Indent(lines[number + 1]) > keyIndent))
                block.Add(lines[++number].Trim());

            // Only a '|' block keeps its line ends; YAML joins the lines of every other form with spaces.
            var inline = run.Groups["inline"].Value.Trim();
            var script = inline.StartsWith('|')
                ? string.Join('\n', block).Replace("\\\n", " ", StringComparison.Ordinal)
                : string.Join(' ', block.Prepend(inline.StartsWith('>') ? "" : inline));

            paths.AddRange(script.Split('\n')
                .Where(line => !line.TrimStart().StartsWith('#'))
                .SelectMany(line => CommandPath().Matches(line))
                .Select(match => match.Groups["path"].Value));
        }

        return paths;
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    private static Dictionary<string, string> TrackedModes()
    {
        using var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["-C", TestPaths.RepoRoot, "ls-files", "-s", "-z"])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);

        // Each entry is "<mode> <object> <stage>\t<path>"; an unmerged path has one entry for each stage.
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\t', 2))
            .DistinctBy(parts => parts[1])
            .ToDictionary(parts => parts[1], parts => parts[0].Split(' ')[0], StringComparer.Ordinal);
    }
}
