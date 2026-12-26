using System.Diagnostics;

namespace StarterApp.Tests.Scripts;

// scripts/dependencies/check-package-drift.py against a scratch repository, with a dotnet and a curl that answer from files.
public sealed class PackageDriftScriptTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("package-drift-tests-").FullName;
    private readonly string _fakeBin;

    public PackageDriftScriptTests()
    {
        _fakeBin = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        var scripts = Directory.CreateDirectory(Path.Combine(_root, "scripts", "dependencies")).FullName;
        File.Copy(Path.Combine(TestPaths.RepoRoot, "scripts", "dependencies", "check-package-drift.py"), Path.Combine(scripts, "check-package-drift.py"));
        File.WriteAllText(Path.Combine(_root, "global.json"), """{"sdk":{"version":"10.0.100"}}""");
        File.WriteAllText(Path.Combine(_root, "Directory.Packages.props"), """
            <Project>
              <ItemGroup>
                <PackageVersion Include="Aspire.Hosting.AppHost" Version="1.0.0" />
                <PackageVersion Include="Pinned.Behind" Version="1.0.0" />
                <PackageVersion Include="Pinned.OldMajor" Version="2.0.0" />
                <PackageVersion Include="Pinned.Deprecated" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """);
        WriteExecutable("curl", """
            #!/usr/bin/env bash
            echo '{"versions":["1.0.0"]}'
            """);
        WriteExecutable("dotnet", $"""
            #!/usr/bin/env bash
            case " $* " in
              *" --include-transitive "*) ;;
              *) cat '{ForBash(Answer("none"))}'; exit 0 ;;
            esac
            case " $* " in
              *" --highest-minor "*) cat '{ForBash(Answer("minor"))}' ;;
              *" --outdated "*) cat '{ForBash(Answer("major"))}' ;;
              *" --deprecated "*) cat '{ForBash(Answer("deprecated"))}' ;;
              *) exit 64 ;;
            esac
            """);
        WriteAnswer("none", "");
        WriteAnswer("minor",
            """{"id":"Pinned.Behind","resolvedVersion":"1.0.0","latestVersion":"1.0.1"},{"id":"Not.Pinned","resolvedVersion":"1.0.0","latestVersion":"1.0.1"}""");
        WriteAnswer("major",
            """{"id":"Pinned.OldMajor","resolvedVersion":"2.0.0","latestVersion":"4.0.0"},{"id":"Not.Pinned","resolvedVersion":"1.0.0","latestVersion":"3.0.0"}""");
        WriteAnswer("deprecated",
            """{"id":"Pinned.Deprecated","resolvedVersion":"1.0.0","deprecationReasons":["Legacy"]},{"id":"Not.Pinned","resolvedVersion":"1.0.0","deprecationReasons":["Legacy"]}""");
    }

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

    [Fact]
    public void APackageNothingReferencesDirectly_IsChecked_WhenItsVersionIsPinned_AndOnlyThen()
    {
        var result = Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Pinned.Behind: 1.0.0 is behind 1.0.1", result.Output, StringComparison.Ordinal);
        Assert.Contains("Pinned.OldMajor: 2.0.0 has a new major out, 4.0.0", result.Output, StringComparison.Ordinal);
        Assert.Contains("Pinned.Deprecated: 1.0.0 is deprecated on NuGet (Legacy)", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("Not.Pinned", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void APinnedTransitivePackage_IsSkippedByADatedLine_LikeAnyOther()
    {
        File.WriteAllText(Path.Combine(_root, ".package-drift-ignore"), """
            Pinned.Behind until 2999-01-01 the package that brings it cannot take 1.0.1
            Pinned.OldMajor@4 until 2999-01-01 the package that brings it is built against 2
            Pinned.Deprecated until 2999-01-01 no replacement yet
            """);

        var result = Run();

        Assert.True(result.ExitCode == 0, result.Output + result.Error);
    }

    [Fact]
    public void WithNothingBehind_TheCheckPasses()
    {
        foreach (var answer in new[] { "minor", "major", "deprecated" })
            WriteAnswer(answer, "");

        var result = Run();

        Assert.True(result.ExitCode == 0, result.Output + result.Error);
    }

    [Fact]
    public void APackageNuGetGivesNoVersionFor_IsNamedOnce_AndTheRestAreStillChecked()
    {
        const string none = """{"id":"Pinned.Behind","resolvedVersion":"1.0.0","latestVersion":"Not found at the sources"}""";
        WriteAnswer("minor", none);
        WriteAnswer("major", none + "," + """{"id":"Pinned.OldMajor","resolvedVersion":"2.0.0","latestVersion":"4.0.0"}""");

        var result = Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(2, result.Output.Split("Pinned.Behind: NuGet gave no version for it").Length);
        Assert.DoesNotContain("is behind", result.Output, StringComparison.Ordinal);
        Assert.Contains("Pinned.OldMajor: 2.0.0 has a new major out, 4.0.0", result.Output, StringComparison.Ordinal);
    }

    private string Answer(string name) => Path.Combine(_root, $"{name}.json");

    private void WriteAnswer(string name, string transitivePackages) =>
        File.WriteAllText(Answer(name), $$"""{"projects":[{"frameworks":[{"topLevelPackages":[],"transitivePackages":[{{transitivePackages}}]}]}]}""");

    private void WriteExecutable(string name, string content)
    {
        var path = Path.Combine(_fakeBin, name);
        File.WriteAllText(path, content.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static string ForBash(string path) => path.Replace('\\', '/');

    private (int ExitCode, string Output, string Error) Run()
    {
        var start = new ProcessStartInfo("python3")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(_root, "scripts", "dependencies", "check-package-drift.py"));
        start.Environment["PATH"] = $"{_fakeBin}{Path.PathSeparator}{Environment.GetEnvironmentVariable("PATH")}";

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("check-package-drift.py did not finish");
        }

        return (process.ExitCode, output.Result, error.Result);
    }
}
