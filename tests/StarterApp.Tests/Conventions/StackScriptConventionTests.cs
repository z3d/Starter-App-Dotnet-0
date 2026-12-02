namespace StarterApp.Tests.Conventions;

// A script that boots the stack builds each project it runs before anything starts, and runs it with --no-build, so compiling never
// counts against a readiness wait.
public partial class StackScriptConventionTests
{
    [GeneratedRegex(@"\bdotnet\s+(?<verb>run|build)\b(?<rest>[^\n]*)")]
    private static partial Regex DotnetCommand();

    [GeneratedRegex(@"--project\s+(?<project>""[^""]+""|\S+)")]
    private static partial Regex RunProject();

    [GeneratedRegex(@"^\s+(?<project>""[^""]+""|[^-\s]\S*)")]
    private static partial Regex BuildProject();

    [Fact]
    public void EveryDotnetRun_IsBuiltFirst_AndRunsWithoutBuilding()
    {
        var scripts = Directory.EnumerateFiles(TestPaths.RepoRoot, "*.sh", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "node_modules" or "bin" or "obj" or ".git"))
            .ToList();
        Assert.NotEmpty(scripts);

        var failures = scripts.SelectMany(path => Violations(Path.GetRelativePath(TestPaths.RepoRoot, path), File.ReadAllText(path))).ToList();

        Assert.True(failures.Count == 0,
            "A script builds each project with 'dotnet build <project> -c Release' before it starts a container or waits, and runs it with " +
            "'dotnet run --project <project> --no-build', so the compile is shown and never counts against a readiness wait:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void TheCheck_SeesARunThatBuilds_AndARunBeforeItsBuild()
    {
        const string built = "dotnet build \"$REPO_ROOT/src/App\" -c Release\ndotnet run --project \"$REPO_ROOT/src/App\" -c Release --no-build\n";
        const string runBuilds = "dotnet build \"$REPO_ROOT/src/App\" -c Release\ndotnet run --project \"$REPO_ROOT/src/App\" -c Release\n";
        const string runBeforeBuild = "dotnet run --project \"$REPO_ROOT/src/App\" -c Release --no-build\ndotnet build \"$REPO_ROOT/src/App\" -c Release\n";
        const string otherProjectBuilt = "dotnet build \"$REPO_ROOT/src/Other\" -c Release\ndotnet run --project \"$REPO_ROOT/src/App\" --no-build\n";
        const string inAComment = "# Run it yourself with `dotnet run --project src/App`.\n";
        const string continued = "dotnet build \"$REPO_ROOT/src/App\" -c Release\nX=1 \\\n  dotnet run --project \"$REPO_ROOT/src/App\" -c Release \\\n  --no-build &\n";

        Assert.Empty(Violations("built.sh", built));
        Assert.Single(Violations("run-builds.sh", runBuilds));
        Assert.Single(Violations("run-before-build.sh", runBeforeBuild));
        Assert.Single(Violations("other-project.sh", otherProjectBuilt));
        Assert.Empty(Violations("comment.sh", inAComment));
        Assert.Empty(Violations("continued.sh", continued));
    }

    private static IEnumerable<string> Violations(string path, string text)
    {
        var built = new HashSet<string>(StringComparer.Ordinal);
        var lines = text.Replace("\\\n", " ", StringComparison.Ordinal).Split('\n');
        for (var number = 0; number < lines.Length; number++)
        {
            var line = lines[number];
            if (line.TrimStart().StartsWith('#'))
                continue;

            foreach (Match command in DotnetCommand().Matches(line))
            {
                var rest = command.Groups["rest"].Value;
                if (command.Groups["verb"].Value == "build")
                {
                    if (BuildProject().Match(rest) is { Success: true } target)
                        built.Add(target.Groups["project"].Value);
                    continue;
                }

                var project = RunProject().Match(rest) is { Success: true } run ? run.Groups["project"].Value : "(the current folder)";
                if (!rest.Contains("--no-build", StringComparison.Ordinal))
                    yield return $"{path}: 'dotnet run --project {project}' builds as it starts; build it first and add --no-build";
                else if (!built.Contains(project))
                    yield return $"{path}: 'dotnet run --project {project}' comes before any 'dotnet build {project}'";
            }
        }
    }
}
