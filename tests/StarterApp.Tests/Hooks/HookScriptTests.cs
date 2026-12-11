using System.Diagnostics;

namespace StarterApp.Tests.Hooks;

public sealed class HookScriptTests : IDisposable
{
    private static readonly string HooksDirectory = Path.Combine(TestPaths.RepoRoot, ".claude", "hooks");
    private static readonly string GitHooksDirectory = Path.Combine(TestPaths.RepoRoot, ".githooks");

    private readonly string _scratch = Directory.CreateTempSubdirectory("hook-tests-").FullName;
    private readonly string _fakeBin;
    private readonly string _toolLog;

    public HookScriptTests()
    {
        _fakeBin = Directory.CreateDirectory(Path.Combine(_scratch, "bin")).FullName;
        _toolLog = Path.Combine(_scratch, "tools.log");
        foreach (var tool in new[] { "dotnet", "npm" })
            WriteExecutable(Path.Combine(_fakeBin, tool), $"#!/usr/bin/env bash\necho \"{tool} $*\" >> '{ForBash(_toolLog)}'\nexit 0\n");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_scratch, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData("pkill -f dotnet")]
    [InlineData("ls; pkill -f dotnet")]
    [InlineData("sudo killall node")]
    [InlineData("bash -c \"cd web; pkill -f vite\"")]
    [InlineData("sh -c 'pkill vite'")]
    [InlineData("eval \"docker system prune -af\"")]
    [InlineData("echo \"a'b\" ; pkill foo ; echo \"c'd\"")]
    [InlineData("pgrep -f vite | xargs kill")]
    [InlineData("kill $(pgrep -f vite)")]
    [InlineData("timeout 5 pkill node")]
    [InlineData("docker rm -f $(docker ps -aq)")]
    [InlineData("podman rmi $(podman images -q)")]
    public void Guard_RefusesKillingByPattern(string command)
    {
        Assert.Equal(2, RunGuard(command).ExitCode);
    }

    [Theory]
    [InlineData("git commit -m \"The guard no longer refuses ; pkill in a message\"")]
    [InlineData("git commit -m 'Explain ; killall and ; podman machine stop'")]
    [InlineData("git commit -F - <<'EOF'\nSubject\n\npkill -f dotnet is refused by the guard\nEOF")]
    public void Guard_AllowsACommitMessageThatNamesARefusedCommand(string command)
    {
        Assert.Equal(0, RunGuard(command).ExitCode);
    }

    [Theory]
    [InlineData("pnpm --dir web exec playwright test")]
    [InlineData("npm run build")]
    [InlineData("npm run e2e:stack")]
    [InlineData("pnpm run build:mock")]
    [InlineData("cd web && npm run e2e")]
    [InlineData("npm ci --no-audit")]
    [InlineData("pnpm install")]
    [InlineData("npx playwright install chromium")]
    [InlineData("dotnet test")]
    [InlineData("dotnet run --project dev/StarterApp.AppHost")]
    [InlineData("dotnet watch --project src/StarterApp.Api")]
    [InlineData("cd web && yarn")]
    public void Guard_ChecksFreeDiskBeforeHeavyWork(string command)
    {
        var result = RunGuard(command, ("AGENT_MIN_FREE_GB", "1000000"));

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("heavy work", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("npm run lint")]
    [InlineData("git status")]
    [InlineData("pnpm --version")]
    [InlineData("yarn --version")]
    [InlineData("git commit -m \"bash -c pkill is refused by the guard\"")]
    public void Guard_LetsLightWorkThroughOnAFullDisk(string command)
    {
        Assert.Equal(0, RunGuard(command, ("AGENT_MIN_FREE_GB", "1000000")).ExitCode);
    }

    [Fact]
    public void PreCommit_NoVerify_PassesADocumentationOnlyTree()
    {
        var repo = NewRepository();
        File.WriteAllText(Path.Combine(repo, "docs", "notes.md"), "changed\n");
        File.WriteAllText(Path.Combine(repo, "README.md"), "changed\n");

        var result = RunPreCommit(repo, "git commit --no-verify -m 'Docs'");

        Assert.Equal(0, result.ExitCode);
        Assert.False(File.Exists(_toolLog), "a documentation-only --no-verify commit runs no build");
    }

    [Theory]
    [InlineData("src/Code.cs", true)]
    [InlineData("src/Code.cs", false)]
    [InlineData("src/Untracked.cs", false)]
    public void PreCommit_NoVerify_RefusesATreeThatChangesCode(string path, bool staged)
    {
        var repo = NewRepository();
        File.WriteAllText(Path.Combine(repo, "docs", "notes.md"), "changed\n");
        File.WriteAllText(Path.Combine(repo, path), "class Changed {}\n");
        if (staged)
            Git(repo, "add", "-A");

        var result = RunPreCommit(repo, "git add -A && git commit --no-verify -m 'Sneak'");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("documentation-only", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void PreCommit_RefusesPushingPastThePrePushGate()
    {
        var result = RunPreCommit(NewRepository(), "git push --no-verify origin HEAD:main");

        Assert.Equal(2, result.ExitCode);
    }

    [Theory]
    [InlineData("git -c core.hooksPath=/dev/null push origin HEAD:main")]
    [InlineData("git --no-pager push --no-verify origin HEAD:main")]
    public void PreCommit_RefusesTheWaysAroundThePrePushGate(string command)
    {
        Assert.Equal(2, RunPreCommit(NewRepository(), command).ExitCode);
    }

    [Fact]
    public void PreCommit_DoesNotReadACommitMessageAsAPush()
    {
        var result = RunPreCommit(NewRepository(), "git commit -m 'Refuse git push --no-verify'");

        Assert.Equal(0, result.ExitCode);
    }

    [Theory]
    [InlineData("git push origin HEAD:main")]
    [InlineData("git commit -m 'Change'")]
    public void PreCommit_RefusesACloneThatRunsNoneOfItsHooks(string command)
    {
        var result = RunPreCommit(NewRepositoryWithAGate(), command);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("core.hooksPath", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void PreCommit_FollowsAPushIntoAnotherCloneThatRunsNoneOfItsHooks()
    {
        var clone = NewRepositoryWithAGate();

        var result = RunPreCommit(NewRepository(), $"cd '{ForBash(clone)}' && git push origin HEAD:main");

        Assert.Equal(2, result.ExitCode);
    }

    [Fact]
    public void PreCommit_LetsAPushThrough_WhenTheCloneRunsItsHooks()
    {
        var repo = NewRepositoryWithAGate();
        Git(repo, "config", "core.hooksPath", ".githooks");

        Assert.Equal(0, RunPreCommit(repo, "git push origin HEAD:main").ExitCode);
    }

    [Fact]
    public void PodmanSocketEnv_PointsTestcontainersAtAPodmanMachine_WhenNoDockerSocketIsLinked()
    {
        WritePodman("/tmp/podman/machine-api.sock", "unix:///run/user/501/podman/podman.sock");

        var result = RunPodmanSocketEnv(("DOCKER_HOST", ""));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            "export DOCKER_HOST=unix:///tmp/podman/machine-api.sock TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/run/user/501/podman/podman.sock",
            result.Output.Trim());
    }

    [Fact]
    public void PodmanSocketEnv_PrintsNothing_WhenDockerHostIsAlreadySet()
    {
        WritePodman("/tmp/podman/machine-api.sock", "unix:///run/user/501/podman/podman.sock");

        var result = RunPodmanSocketEnv(("DOCKER_HOST", "unix:///somewhere/else.sock"));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void PrePush_RunsOnlyTheTestsThatReadDocumentationForADocumentationOnlyPush()
    {
        var repo = NewRepository();
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(repo, "docs", "notes.md"), "changed\n");
        Commit(repo, "Docs");

        var result = RunPrePush(repo, before);

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal([DocumentationTests], DotnetCommands());
    }

    [Fact]
    public void PrePush_FailsADocumentationOnlyPushWhenATestThatReadsItFails()
    {
        WriteExecutable(Path.Combine(_fakeBin, "dotnet"), "#!/usr/bin/env bash\n[ \"$1\" = test ] && exit 1\nexit 0\n");
        var repo = NewRepository();
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(repo, "docs", "notes.md"), "changed\n");
        Commit(repo, "Docs");

        Assert.NotEqual(0, RunPrePush(repo, before).ExitCode);
    }

    [Fact]
    public void PreCommit_RunsOnlyTheTestsThatReadDocumentationForADocumentationOnlyCommit()
    {
        var repo = NewRestoredRepository();
        File.WriteAllText(Path.Combine(repo, "docs", "notes.md"), "changed\n");

        var result = RunPreCommit(repo, "git commit -am 'Docs'");

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal([DocumentationTests], DotnetCommands());
    }

    [Fact]
    public void PreCommit_RefusesADocumentationOnlyCommitWhenATestThatReadsItFails()
    {
        WriteExecutable(Path.Combine(_fakeBin, "dotnet"), "#!/usr/bin/env bash\n[ \"$1\" = test ] && exit 1\nexit 0\n");
        var repo = NewRestoredRepository();
        File.WriteAllText(Path.Combine(repo, "docs", "notes.md"), "changed\n");

        Assert.Equal(2, RunPreCommit(repo, "git commit -am 'Docs'").ExitCode);
    }

    [Fact]
    public void DocChecks_NamesTestClassesThatExist()
    {
        var script = File.ReadAllText(Path.Combine(GitHooksDirectory, "doc-checks"));
        var named = Regex.Matches(script, "FullyQualifiedName~([A-Za-z]+)").Select(match => match.Groups[1].Value).ToList();
        var classes = typeof(HookScriptTests).Assembly.GetTypes().Select(type => type.Name).ToHashSet();

        Assert.NotEmpty(named);
        Assert.DoesNotContain(named, name => !classes.Contains(name));
    }

    [Fact]
    public void TheDocsWorkflow_RunsTheSameTests_ForThePathsCiSkips()
    {
        var workflows = Path.Combine(TestPaths.RepoRoot, ".github", "workflows");
        var docs = File.ReadAllText(Path.Combine(workflows, "docs.yml"));
        var ci = File.ReadAllText(Path.Combine(workflows, "ci.yml"));

        Assert.Contains(".githooks/doc-checks", docs, StringComparison.Ordinal);
        foreach (var path in new[] { "docs/**", "**/*.md" })
        {
            Assert.Equal(2, Occurrences(docs, $"- '{path}'"));
            Assert.Equal(2, Occurrences(ci, $"- '!{path}'"));
        }

        static int Occurrences(string text, string value) => text.Split(value).Length - 1;
    }

    [Fact]
    public void Ci_VerifiesFormattingAsThePrePushGateDoes_InAJobBesideTheBuild()
    {
        var ci = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "ci.yml"));
        var gate = Regex.Match(File.ReadAllText(Path.Combine(GitHooksDirectory, "pre-push")), @"^(dotnet format [^|\n]*?) \|\|", RegexOptions.Multiline);
        var jobs = Regex.Split(ci[ci.IndexOf("\njobs:\n", StringComparison.Ordinal)..], @"^  (?=[A-Za-z0-9_-]+:\s*$)", RegexOptions.Multiline)
            .Skip(1)
            .ToDictionary(block => block[..block.IndexOf(':', StringComparison.Ordinal)], block => block);
        var formatting = jobs.Where(job => job.Value.Contains("run: dotnet format", StringComparison.Ordinal)).ToList();

        Assert.True(gate.Success, ".githooks/pre-push runs no dotnet format.");
        Assert.True(formatting.Count == 1, "ci.yml should run dotnet format in one job; it runs it in: " + string.Join(", ", formatting.Select(job => job.Key)));
        var (name, steps) = formatting[0];
        Assert.True(name != "build", "ci.yml's build job runs dotnet format; it belongs in a job of its own, so the build's limit does not carry it.");
        Assert.True(!steps.Contains("needs:", StringComparison.Ordinal), $"ci.yml's {name} job waits on another job, which can skip it.");
        Assert.True(steps.Contains("./.github/actions/dotnet-build", StringComparison.Ordinal), $"ci.yml's {name} job does not restore; dotnet format on an unrestored tree reports every using as unnecessary.");
        Assert.True(steps.Contains("run: " + gate.Groups[1].Value + "\n", StringComparison.Ordinal), $"ci.yml's {name} job should run the pre-push gate's check, `{gate.Groups[1].Value}`, over the whole solution.");
    }

    [Fact]
    public void PreCommit_ChecksTheWhitespaceOfTheCSharpFilesTheCommitChanges()
    {
        var repo = NewRestoredRepository();
        File.WriteAllText(Path.Combine(repo, "src", "Code.cs"), "class Changed {}\n");
        File.WriteAllText(Path.Combine(repo, "src", "Untracked.cs"), "class Untracked {}\n");
        File.WriteAllText(Path.Combine(repo, "web", "package.json"), "{ }\n");

        var result = RunPreCommit(repo, "git add -A && git commit -m 'Change'");

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal(
            ["dotnet format whitespace --folder --verify-no-changes --verbosity minimal --include src/Code.cs src/Untracked.cs", "dotnet build --no-restore", "dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --no-build --filter Category!=Integration"],
            DotnetCommands());
    }

    [Fact]
    public void PreCommit_BuildsAndTestsWhenNoCSharpFileChanged()
    {
        var repo = NewRestoredRepository();
        File.WriteAllText(Path.Combine(repo, "web", "package.json"), "{ }\n");
        File.Delete(Path.Combine(repo, "src", "Code.cs"));

        var result = RunPreCommit(repo, "git commit -am 'Web only'");

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal(["dotnet build --no-restore", "dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --no-build --filter Category!=Integration"], DotnetCommands());
    }

    [Theory]
    [InlineData(".editorconfig", 1)]
    [InlineData("src/.editorconfig", 1)]
    [InlineData("src/Code.cs", 51)]
    public void PreCommit_ChecksEveryFileWhenTheRulesChangeOrTheFilesWouldNotFitACommandLine(string path, int newFiles)
    {
        var repo = NewRestoredRepository();
        File.WriteAllText(Path.Combine(repo, path), "changed\n");
        for (var index = 0; index < newFiles; index++)
            File.WriteAllText(Path.Combine(repo, "src", $"New{index}.cs"), "class New {}\n");

        var result = RunPreCommit(repo, "git add -A && git commit -m 'Rules'");

        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal("dotnet format whitespace --folder --verify-no-changes --verbosity minimal", DotnetCommands()[0]);
    }

    [Theory]
    [InlineData("tests/StarterApp.Tests/packages.lock.json")]
    [InlineData("Directory.Packages.props")]
    public void PreCommit_RestoresWhenTheRestoreIsOlderThanWhatItWasMadeFrom(string input)
    {
        var repo = NewRestoredRepository();
        File.WriteAllText(Path.Combine(repo, input), "{}\n");
        Commit(repo, "Dependencies");
        var assets = Path.Combine(repo, "tests", "StarterApp.Tests", "obj", "project.assets.json");
        File.SetLastWriteTimeUtc(assets, DateTime.UtcNow.AddDays(-30));
        File.WriteAllText(Path.Combine(repo, "web", "package.json"), "{ }\n");

        var first = RunPreCommit(repo, "git commit -am 'Change'");
        var second = RunPreCommit(repo, "git commit -am 'Change'");

        Assert.True(first.ExitCode == 0, first.Error);
        Assert.True(second.ExitCode == 0, second.Error);
        Assert.Contains("restoring first", first.Error, StringComparison.Ordinal);
        Assert.Equal(["dotnet restore", "dotnet build --no-restore", "dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --no-build --filter Category!=Integration", "dotnet build --no-restore", "dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --no-build --filter Category!=Integration"], DotnetCommands());
    }

    [Theory]
    [InlineData("tests/StarterApp.Tests/packages.lock.json")]
    [InlineData("Directory.Packages.props")]
    public void PreCommit_RestoresOnce_WhenTheClockIsBehindWhatTheRestoreWasMadeFrom(string input)
    {
        var repo = NewRestoredRepository();
        File.WriteAllText(Path.Combine(repo, input), "{}\n");
        Commit(repo, "Dependencies");
        File.SetLastWriteTimeUtc(Path.Combine(repo, input), DateTime.UtcNow.AddMinutes(10));
        File.SetLastWriteTimeUtc(Path.Combine(repo, "tests", "StarterApp.Tests", "obj", "project.assets.json"), DateTime.UtcNow.AddDays(-30));
        File.WriteAllText(Path.Combine(repo, "web", "package.json"), "{ }\n");

        var first = RunPreCommit(repo, "git commit -am 'Change'");
        var second = RunPreCommit(repo, "git commit -am 'Change'");

        Assert.True(first.ExitCode == 0, first.Error);
        Assert.True(second.ExitCode == 0, second.Error);
        Assert.Equal(["dotnet restore", "dotnet build --no-restore", "dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --no-build --filter Category!=Integration", "dotnet build --no-restore", "dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --no-build --filter Category!=Integration"], DotnetCommands());
    }

    [Fact]
    public void PrePush_RunsTheFullGateForACodeChange()
    {
        var repo = NewRepository();
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(repo, "src", "Code.cs"), "class Changed {}\n");
        Commit(repo, "Code");

        var result = RunPrePush(repo, before);

        Assert.Equal(0, result.ExitCode);
        var log = File.ReadAllText(_toolLog);
        Assert.Contains("dotnet format --verify-no-changes", log, StringComparison.Ordinal);
        Assert.Contains("dotnet build", log, StringComparison.Ordinal);
        Assert.Contains("dotnet test --no-build", log, StringComparison.Ordinal);
        Assert.Contains("npm run typecheck", log, StringComparison.Ordinal);
        Assert.Contains("npm test", log, StringComparison.Ordinal);
    }

    [Fact]
    public void PrePush_FailsWhenTheGateFails()
    {
        WriteExecutable(Path.Combine(_fakeBin, "dotnet"), "#!/usr/bin/env bash\n[ \"$1\" = test ] && exit 1\nexit 0\n");
        var repo = NewRepository();
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(repo, "src", "Code.cs"), "class Changed {}\n");
        Commit(repo, "Code");

        Assert.NotEqual(0, RunPrePush(repo, before).ExitCode);
    }

    [Fact]
    public void PrePush_RefusesUntrackedSourceThePushDoesNotCarry()
    {
        var repo = NewRepository();
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(repo, "src", "Code.cs"), "class Changed {}\n");
        Commit(repo, "Code");
        File.WriteAllText(Path.Combine(repo, "src", "Forgotten.cs"), "class Forgotten {}\n");

        var result = RunPrePush(repo, before);

        Assert.NotEqual(0, result.ExitCode);
        Assert.False(File.Exists(_toolLog), "the gate does not build a tree the push does not match");
    }

    [Fact]
    public void PrePush_ReadsALargePushsPathsWithoutCuttingOffItsWriter()
    {
        var repo = NewRepository();
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        for (var i = 0; i < 2_000; i++)
            File.WriteAllText(Path.Combine(repo, "src", $"a-changed-file-with-a-long-name-{i:D4}.cs"), "class Changed {}\n");
        Commit(repo, "Many files");
        var head = Git(repo, "rev-parse", "HEAD").Trim();

        // A parent that ignores SIGPIPE turns a reader that stops early into a write error, not a silent exit.
        var result = Run(Bash, ["-c", "trap '' PIPE; exec \"$BASH\" \"$@\"", "bash", Path.Combine(GitHooksDirectory, "pre-push"), "origin", "https://example/repo.git"], repo,
            $"refs/heads/main {head} refs/heads/main {before}\n");

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("Broken pipe", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("write error", result.Error, StringComparison.Ordinal);
        Assert.Contains("dotnet build", File.ReadAllText(_toolLog), StringComparison.Ordinal);
    }

    [Fact]
    public void CiStatus_AttributesEachFailedRunToItsOwnCause()
    {
        var repo = NewRepository();
        Git(repo, "remote", "add", "origin", "https://github.com/example/repo.git");
        var runs = JsonSerializer.Serialize(new[]
        {
            new { databaseId = 2, workflowName = "CI Build", status = "completed", conclusion = "failure", createdAt = "2026-10-23T02:00:00Z", url = "https://example/2" },
            new { databaseId = 1, workflowName = "CodeQL", status = "completed", conclusion = "failure", createdAt = "2026-10-23T01:00:00Z", url = "https://example/1" },
        });
        File.WriteAllText(Path.Combine(_scratch, "runs.json"), runs);
        WriteExecutable(Path.Combine(_fakeBin, "gh"), $$"""
            #!/usr/bin/env bash
            case "$1 $2" in
              "workflow list") printf 'CI Build\nCodeQL\n' ;;
              "run list")
                while [ $# -gt 0 ]; do [ "$1" = --workflow ] && name=$2; shift; done
                python3 -c 'import json,sys; print(json.dumps([r for r in json.load(open(sys.argv[1])) if r["workflowName"] == sys.argv[2]][:1]))' '{{ForBash(Path.Combine(_scratch, "runs.json"))}}' "$name" ;;
              "run view")
                if [ "$3" = 1 ]; then echo "X The job was not started because recent account payments have failed or your spending limit needs to be increased."
                else echo "X Unit tests failed"; fi ;;
            esac
            """);

        var result = Run(Bash, [Path.Combine(HooksDirectory, "ci-status.sh")], repo, "{}", ("CLAUDE_PROJECT_DIR", repo));

        Assert.Equal(0, result.ExitCode);
        var message = JsonDocument.Parse(result.Output).RootElement.GetProperty("systemMessage").GetString()!;
        var lines = message.Split('\n');
        Assert.Contains(lines, line => line.Contains("CodeQL: GitHub never started the jobs", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("CI Build: failure on 2026-10-23", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("CI Build", StringComparison.Ordinal) && line.Contains("never started", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://github.com/example/repo.git", "github.com/example/repo")]
    [InlineData("https://git.example.com/example/repo.git", "git.example.com/example/repo")]
    [InlineData("https://user:token@git.example.com/example/repo", "git.example.com/example/repo")]
    [InlineData("git@git.example.com:example/repo.git", "git.example.com/example/repo")]
    [InlineData("ssh://git@git.example.com:22/example/repo.git", "git.example.com/example/repo")]
    public void CiStatus_AsksTheHostTheRemoteNames(string remote, string expected)
    {
        var repo = NewRepository();
        Git(repo, "remote", "add", "origin", remote);
        WriteExecutable(Path.Combine(_fakeBin, "gh"), $"#!/usr/bin/env bash\necho \"gh $*\" >> '{ForBash(_toolLog)}'\nexit 0\n");

        var result = Run(Bash, [Path.Combine(HooksDirectory, "ci-status.sh")], repo, "{}", ("CLAUDE_PROJECT_DIR", repo));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"gh workflow list -R {expected} ", File.ReadAllText(_toolLog), StringComparison.Ordinal);
    }

    [Fact]
    public void CiStatus_IgnoresARemoteThatIsAPath()
    {
        var repo = NewRepository();
        Git(repo, "remote", "add", "origin", "../example/repo");
        WriteExecutable(Path.Combine(_fakeBin, "gh"), $"#!/usr/bin/env bash\necho \"gh $*\" >> '{ForBash(_toolLog)}'\nexit 0\n");

        var result = Run(Bash, [Path.Combine(HooksDirectory, "ci-status.sh")], repo, "{}", ("CLAUDE_PROJECT_DIR", repo));

        Assert.Equal(0, result.ExitCode);
        Assert.False(File.Exists(_toolLog));
    }

    [Theory]
    [InlineData("{{.Server.OsArch}}", "linux/arm64")]
    [InlineData("{{.Server.Os}}/{{.Server.Arch}}", "linux/amd64")]
    public void DevIdp_RunsForTheEnginesOwnPlatform(string templateTheEngineAccepts, string platform)
    {
        Assert.Contains($"engine run -d --name idp --platform {platform} -e ", StartDevIdp(templateTheEngineAccepts, platform), StringComparison.Ordinal);
    }

    [Fact]
    public void DevIdp_NamesNoPlatformWhenTheEngineDoesNotSay()
    {
        Assert.Contains("engine run -d --name idp -e ", StartDevIdp("none", string.Empty), StringComparison.Ordinal);
    }

    private string StartDevIdp(string templateTheEngineAccepts, string platform)
    {
        WriteExecutable(Path.Combine(_fakeBin, "engine"), $"""
            #!/usr/bin/env bash
            echo "engine $*" >> '{ForBash(_toolLog)}'
            [ "$1" = version ] || exit 0
            [ "$3" = '{templateTheEngineAccepts}' ] && echo '{platform}' && exit 0
            printf 'linux/half/'
            exit 125

            """);
        WriteExecutable(Path.Combine(_fakeBin, "curl"), "#!/usr/bin/env bash\nexit 0\n");
        var script = ForBash(Path.Combine(TestPaths.RepoRoot, "scripts", "lib", "dev-idp.sh"));
        var result = Run(Bash, ["-c", $"set -euo pipefail; source '{script}'; idp_start idp 8090 /repo"], _scratch, string.Empty, ("CONTAINER_CLI", "engine"));
        Assert.True(result.ExitCode == 0, result.Error);
        return File.ReadAllText(_toolLog);
    }

    private ProcessResult RunGuard(string command, params (string Name, string Value)[] environment)
    {
        var payload = JsonSerializer.Serialize(new { tool_input = new { command } });
        return Run(Bash, [Path.Combine(HooksDirectory, "shared-machine-guard.sh")], _scratch, payload,
            [("CLAUDE_PROJECT_DIR", _scratch), .. environment]);
    }

    private ProcessResult RunPreCommit(string repo, string command)
    {
        var payload = JsonSerializer.Serialize(new { tool_input = new { command }, cwd = repo });
        return Run(Bash, [Path.Combine(HooksDirectory, "pre-commit.sh")], repo, payload);
    }

    private ProcessResult RunPrePush(string repo, string remoteSha)
    {
        var head = Git(repo, "rev-parse", "HEAD").Trim();
        return Run(Bash, [Path.Combine(GitHooksDirectory, "pre-push"), "origin", "https://example/repo.git"], repo,
            $"refs/heads/main {head} refs/heads/main {remoteSha}\n");
    }

    private string NewRepository()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_scratch, "repo-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        Git(repo, "init", "-q", "-b", "main");
        Directory.CreateDirectory(Path.Combine(repo, "docs"));
        Directory.CreateDirectory(Path.Combine(repo, "src"));
        Directory.CreateDirectory(Path.Combine(repo, "web", "node_modules"));
        File.WriteAllText(Path.Combine(repo, ".gitignore"), "node_modules/\n");
        File.WriteAllText(Path.Combine(repo, "docs", "notes.md"), "notes\n");
        File.WriteAllText(Path.Combine(repo, "README.md"), "readme\n");
        File.WriteAllText(Path.Combine(repo, "src", "Code.cs"), "class Code {}\n");
        File.WriteAllText(Path.Combine(repo, "web", "package.json"), "{}\n");
        Commit(repo, "Initial");
        return repo;
    }

    private string NewRepositoryWithAGate()
    {
        var repo = NewRepository();
        WriteExecutable(Path.Combine(Directory.CreateDirectory(Path.Combine(repo, ".githooks")).FullName, "pre-push"), "#!/usr/bin/env bash\nexit 0\n");
        return repo;
    }

    private string NewRestoredRepository()
    {
        var repo = NewRepository();
        var tests = Directory.CreateDirectory(Path.Combine(repo, "tests", "StarterApp.Tests")).FullName;
        File.WriteAllText(Path.Combine(tests, "StarterApp.Tests.csproj"), "<Project />\n");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), "node_modules/\nobj/\n");
        Commit(repo, "Tests project");
        var assets = Path.Combine(Directory.CreateDirectory(Path.Combine(tests, "obj")).FullName, "project.assets.json");
        File.WriteAllText(assets, "{}\n");
        File.SetLastWriteTimeUtc(assets, DateTime.UtcNow.AddMinutes(5));
        return repo;
    }

    private const string DocumentationTests = "dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --filter FullyQualifiedName~RecordFolderConventionTests|FullyQualifiedName~AgentInstructionConventionTests|FullyQualifiedName~TeachingMaterialConventionTests";

    private string[] DotnetCommands() => [.. File.ReadAllLines(_toolLog).Where(line => line != "dotnet --version")];

    private void Commit(string repo, string message)
    {
        Git(repo, "add", "-A");
        Git(repo, "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "core.hooksPath=/dev/null", "commit", "-q", "-m", message);
    }

    private string Git(string repo, params string[] args)
    {
        var result = Run("git", args, repo, string.Empty);
        Assert.True(result.ExitCode == 0, $"git {string.Join(' ', args)} failed: {result.Error}");
        return result.Output;
    }

    private void WritePodman(string machineSocket, string guestSocket) =>
        WriteExecutable(Path.Combine(_fakeBin, "podman"),
            $"#!/usr/bin/env bash\ncase \"$1\" in machine) echo '{machineSocket}' ;; info) echo '{guestSocket}' ;; *) exit 1 ;; esac\n");

    private ProcessResult RunPodmanSocketEnv(params (string Name, string Value)[] environment) =>
        Run(Bash, [Path.Combine(GitHooksDirectory, "podman-socket-env")], _scratch, string.Empty,
            [("STARTERAPP_DOCKER_SOCKET", Path.Combine(_scratch, "no-docker.sock")), .. environment]);

    private static void WriteExecutable(string path, string content)
    {
        File.WriteAllText(path, content.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private ProcessResult Run(string fileName, IEnumerable<string> args, string workingDirectory, string stdin, params (string Name, string Value)[] environment)
    {
        var start = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        foreach (var inherited in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.Ordinal)).ToList())
            start.Environment.Remove(inherited);
        start.Environment["PATH"] = $"{_fakeBin}{Path.PathSeparator}{Environment.GetEnvironmentVariable("PATH")}";
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["HOME"] = _scratch;
        start.Environment.Remove("CLAUDECODE");
        foreach (var (name, value) in environment)
            start.Environment[name] = value;

        using var process = Process.Start(start)!;
        process.StandardInput.Write(stdin);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} {string.Join(' ', args)} did not finish");
        }

        return new ProcessResult(process.ExitCode, output.Result, error.Result);
    }

    // On Windows, "bash" on PATH can be WSL's launcher, which cannot see these paths; Git for Windows ships its own beside git.
    private static readonly string Bash = OperatingSystem.IsWindows() ? FindGitBash() ?? "bash" : "bash";

    private static string? FindGitBash()
    {
        var git = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator)
            .Select(directory => Path.Combine(directory, "git.exe"))
            .FirstOrDefault(File.Exists);
        if (git is null)
            return null;
        var root = Path.GetDirectoryName(Path.GetDirectoryName(git))!;
        return new[] { Path.Combine(root, "bin", "bash.exe"), Path.Combine(root, "usr", "bin", "bash.exe") }.FirstOrDefault(File.Exists);
    }

    private static string ForBash(string path) => path.Replace('\\', '/');

    private sealed record ProcessResult(int ExitCode, string Output, string Error);
}
