using System.Diagnostics;
using System.Globalization;

namespace StarterApp.Tests.Scripts;

// tests/mutation/run-mutation.sh against a scratch repository, with a dotnet that takes only the options Stryker has and writes the report it is told to.
// Its weekly run once passed having scored nothing, and once stopped at an argument Stryker does not have; neither shows in the score of what did run.
public sealed class MutationScriptTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutation-script-tests-").FullName;

    public MutationScriptTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "bin"));
        Directory.CreateDirectory(Path.Combine(_root, "tests", "mutation"));
        Directory.CreateDirectory(Path.Combine(_root, "tests", typeof(MutationScriptTests).Assembly.GetName().Name!));
        File.Copy(Path.Combine(TestPaths.RepoRoot, "tests", "mutation", "run-mutation.sh"), Script);
        var dotnet = Path.Combine(_root, "bin", "dotnet");
        File.WriteAllText(dotnet, """
            #!/usr/bin/env bash
            [ "$1" = tool ] && exit 0
            [ "$1" = stryker ] || { echo "unexpected: $*" >&2; exit 64; }
            shift
            while [ $# -gt 0 ]; do
              case "$1" in
                --mutate) echo "mutates $2"; shift 2 ;;
                --test-case-filter) echo "tests $2"; shift 2 ;;
                --test-runner|--project|--solution|--reporter|--break-at) shift 2 ;;
                --output) out=$2; shift 2 ;;
                *) echo "Unrecognized command or argument '$1'" >&2; exit 1 ;;
              esac
            done
            mkdir -p "$out"
            name=$(basename "$out")
            count() { local v="$1_$( [ "$name" = Modules ] && echo MODULES || echo PROJECT )"; echo "${!v:-0}"; }
            each() { local i; for ((i = 0; i < $1; i++)); do echo "{\"status\":\"$2\"}"; done; }
            mutants=$(each "$(count KILLED)" Killed; each "$(count SURVIVED)" Survived)
            # A fault in a value set once, when its class loads: whether a test sees it is chance, so no score below counts it.
            mutants+=$'\n{"status":"Survived","static":true}'
            echo "{\"files\":{\"a.cs\":{\"mutants\":[$(grep . <<< "$mutants" | paste -sd, -)]}}}" > "$out/mutation-report.json"
            echo "ran $name"
            """.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(dotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private string Script => Path.Combine(_root, "tests", "mutation", "run-mutation.sh");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData(9, 1, 8, 2, 0, "Modules: 80%")]
    [InlineData(9, 1, 7, 3, 1, "Below the 80% floor: Modules")]
    [InlineData(9, 1, 0, 0, 1, "Nothing was measured in: Modules")]
    [InlineData(0, 0, 8, 2, 1, "Nothing was measured in: Shared")]
    public void TheProjectsAndTheModules_AreBothRun_AndAScoreOfNothingFails(int projectKilled, int projectSurvived, int modulesKilled, int modulesSurvived, int exitCode, string says)
    {
        var result = Run("Shared.csproj", "Claims Payments", projectKilled, projectSurvived, modulesKilled, modulesSurvived);

        Assert.Equal((exitCode, ""), (result.ExitCode, result.Error));
        Assert.Contains("ran Shared", result.Output, StringComparison.Ordinal);
        Assert.Contains("ran Modules", result.Output, StringComparison.Ordinal);
        Assert.Contains(says, result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void ACalculationOutsideADomainFolder_IsMutatedWithTheModules_AndScoredByItsModulesTests()
    {
        var result = Run("", "Claims", 0, 0, 8, 2, calculations: "Payments/Contracts/Shares.cs");

        Assert.Equal((0, ""), (result.ExitCode, result.Error));
        Assert.Contains("mutates **/Modules/Claims/Domain/*.cs", result.Output, StringComparison.Ordinal);
        Assert.Contains("mutates **/Modules/Payments/Contracts/Shares.cs", result.Output, StringComparison.Ordinal);
        Assert.Matches(@"tests .*Tests\.Modules\.Claims\|.*Tests\.Modules\.Payments", result.Output);
    }

    [Fact]
    public void ARunOverOneModule_IsScoredByTheTestsOfThemAll()
    {
        var result = Run("", "Claims", 0, 0, 8, 2, testsOf: "Claims Payments");

        Assert.Equal((0, ""), (result.ExitCode, result.Error));
        Assert.DoesNotContain("mutates **/Modules/Payments", result.Output, StringComparison.Ordinal);
        Assert.Matches(@"tests .*Tests\.Modules\.Claims\|.*Tests\.Modules\.Payments", result.Output);
    }

    [Theory]
    [InlineData("Claims", "")]
    [InlineData("Payments", "")]
    [InlineData("", "Quotes/Contracts/Shares.cs")]
    public void APart_IsScoredByExactlyTheTestsOfTheWholeRun(string modules, string calculations)
    {
        const string all = "Claims Payments Quotes";
        static string Tests(string output) => Assert.Single(output.Split('\n'), line => line.StartsWith("tests ", StringComparison.Ordinal));

        var whole = Run("", "Claims Payments", 0, 0, 8, 2, "Quotes/Contracts/Shares.cs", all);
        var part = Run("", modules, 0, 0, 8, 2, calculations, all);

        Assert.Equal((0, 0), (whole.ExitCode, part.ExitCode));
        Assert.Equal(Tests(whole.Output), Tests(part.Output));
        Assert.Single(part.Output.Split('\n'), line => line.StartsWith("mutates ", StringComparison.Ordinal));
    }

    [Fact]
    public void ARunNamingNothing_Fails()
    {
        var result = Run("", "", 0, 0, 0, 0);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("PROJECTS, MODULES and CALCULATIONS are all empty", result.Output, StringComparison.Ordinal);
    }

    private (int ExitCode, string Output, string Error) Run(string projects, string modules, int projectKilled, int projectSurvived, int modulesKilled, int modulesSurvived, string calculations = "", string testsOf = "")
    {
        var start = new ProcessStartInfo("bash") { WorkingDirectory = _root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(Script);
        start.Environment["PATH"] = $"{Path.Combine(_root, "bin")}{Path.PathSeparator}{Environment.GetEnvironmentVariable("PATH")}";
        start.Environment["PROJECTS"] = projects;
        start.Environment["MODULES"] = modules;
        start.Environment["CALCULATIONS"] = calculations;
        start.Environment["TESTS_OF"] = testsOf;
        start.Environment["BREAK_AT"] = "80";
        foreach (var (name, count) in new[] { ("KILLED_PROJECT", projectKilled), ("SURVIVED_PROJECT", projectSurvived), ("KILLED_MODULES", modulesKilled), ("SURVIVED_MODULES", modulesSurvived) })
            start.Environment[name] = count.ToString(CultureInfo.InvariantCulture);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("run-mutation.sh did not finish");
        }

        return (process.ExitCode, output.Result, error.Result);
    }
}
