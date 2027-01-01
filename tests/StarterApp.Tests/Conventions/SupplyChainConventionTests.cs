namespace StarterApp.Tests.Conventions;

public class SupplyChainConventionTests : ConventionTestBase
{
    [Fact]
    public void Dockerfiles_MustPinBaseImagesByDigest()
    {
        var failures = new List<string>();

        foreach (var dockerfile in EnumerateDockerfiles())
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(dockerfile))
            {
                lineNumber++;
                var trimmed = line.TrimStart();
                if (!trimmed.StartsWith("FROM ", StringComparison.OrdinalIgnoreCase))
                    continue;

                var imageRef = ParseFromImageReference(trimmed);
                if (imageRef is null || IsBuildStageReference(imageRef))
                    continue;

                if (!imageRef.Contains("@sha256:", StringComparison.Ordinal))
                    failures.Add($"{FormatPath(dockerfile)}:{lineNumber} base image '{imageRef}' is pinned by a mutable tag. " +
                                 "Pin it by immutable digest (tag@sha256:...) so a repointed tag cannot silently change the build. " +
                                 "Resolve with: docker buildx imagetools inspect <image>.");
            }
        }

        Assert.True(failures.Count == 0,
            "Docker base images must be pinned by immutable @sha256 digest (supply-chain finding M1):\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void NuGetConfig_MustRestrictSourcesAndMapAllPackagesToNuGetOrg()
    {
        var configPath = Path.Combine(TestPaths.RepoRoot, "NuGet.config");
        Assert.True(File.Exists(configPath),
            "A repo-root NuGet.config must exist to constrain package feeds (supply-chain finding L1).");

        var document = XDocument.Load(configPath);

        var packageSources = document.Root?.Elements("packageSources").SingleOrDefault();
        Assert.True(packageSources is not null, "NuGet.config must declare a <packageSources> section.");

        Assert.True(packageSources!.Elements("clear").Any(),
            "<packageSources> must <clear/> inherited sources so a machine/user feed cannot inject a dependency-confusion path.");

        var sourceAdds = packageSources.Elements("add").ToList();
        Assert.True(sourceAdds.Count == 1,
            "Exactly one package source (nuget.org) must be declared; additional feeds reopen dependency-confusion risk.");
        Assert.Contains("api.nuget.org", (string?)sourceAdds[0].Attribute("value") ?? string.Empty, StringComparison.Ordinal);

        var mapping = document.Root?.Elements("packageSourceMapping").SingleOrDefault();
        Assert.True(mapping is not null,
            "<packageSourceMapping> must bind package ids to nuget.org (primary dependency-confusion defense).");

        var wildcardMapped = mapping!.Elements("packageSource")
            .Any(ps => ps.Elements("package").Any(p => (string?)p.Attribute("pattern") == "*"));
        Assert.True(wildcardMapped,
            "packageSourceMapping must map the '*' pattern so every package id resolves only from the declared source.");
    }

    [Fact]
    public void GlobalJson_MustPinSdkVersion()
    {
        var globalJsonPath = Path.Combine(TestPaths.RepoRoot, "global.json");
        Assert.True(File.Exists(globalJsonPath),
            "A repo-root global.json must pin the SDK band so the build toolchain is reproducible.");

        var content = File.ReadAllText(globalJsonPath);
        Assert.Contains("\"sdk\"", content, StringComparison.Ordinal);
        Assert.Contains("\"version\"", content, StringComparison.Ordinal);
        Assert.Contains("\"rollForward\"", content, StringComparison.Ordinal);
    }

    // The action skips GitHub's NuGet cache on a self-hosted runner, which keeps its own packages; a scan that fetched it lost up to 20 of its 45 minutes.
    [Fact]
    public void Workflows_SetUpDotNetOnlyThroughTheSharedAction()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, ".github", "workflows"), "*.yml")
            .Where(workflow => File.ReadAllText(workflow).Contains("actions/setup-dotnet@", StringComparison.Ordinal))
            .Select(FormatPath)
            .ToList();

        Assert.True(offenders.Count == 0,
            "use ./.github/actions/dotnet-build (build: 'false' to stop after the restore) in place of actions/setup-dotnet in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void CodeQl_AnalysesEveryLanguageTheRepositoryShips()
    {
        var workflow = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, ".github", "workflows", "codeql.yml"));
        var expected = new List<string> { "csharp" };
        if (File.Exists(Path.Combine(TestPaths.RepoRoot, "web", "package.json")))
            expected.Add("javascript-typescript");

        var missing = expected
            .Where(language => !Regex.IsMatch(workflow, $@"(?m)^\s*(?:languages:|language:\s*\[)[^\n]*\b{Regex.Escape(language)}\b"))
            .ToList();

        Assert.True(missing.Count == 0,
            "codeql.yml must analyse every language the repository ships; missing: " + string.Join(", ", missing));
    }

    [Fact]
    public void TrivyScans_RunABinaryInstalledInTheRunnersOwnTempFolder()
    {
        var failures = new List<string>();
        var scans = 0;

        foreach (var (file, unit, steps) in WorkflowUnits())
        {
            var installedHere = false;
            foreach (var step in steps)
            {
                if (step.Contains("uses: aquasecurity/setup-trivy@", StringComparison.Ordinal))
                {
                    var perRunner = Regex.IsMatch(step, @"uses: aquasecurity/setup-trivy@[0-9a-f]{40}\b")
                        && step.Contains("path: ${{ runner.temp }}/", StringComparison.Ordinal)
                        && Regex.IsMatch(step, @"(?m)^\s*version: v\d+\.\d+\.\d+\s*$");
                    if (!perRunner)
                        failures.Add($"{file} {unit}: setup-trivy must be pinned by commit, take `path: ${{{{ runner.temp }}}}/...` and a fixed `version: vX.Y.Z`.");
                    installedHere |= perRunner;
                }

                if (!step.Contains("uses: aquasecurity/trivy-action@", StringComparison.Ordinal))
                    continue;

                scans++;
                if (!Regex.IsMatch(step, @"(?m)^\s*skip-setup-trivy: true\s*$"))
                    failures.Add($"{file} {unit}: a trivy-action step without `skip-setup-trivy: true` installs Trivy into $HOME/.local/bin/trivy-bin, which runners sharing a home folder overwrite while another job runs it (\"Text file busy\").");
                if (!installedHere)
                    failures.Add($"{file} {unit}: a trivy-action step with no aquasecurity/setup-trivy step before it in the same job installing into ${{{{ runner.temp }}}}.");
            }
        }

        Assert.True(scans > 0, "No workflow uses aquasecurity/trivy-action; the check would pass on nothing.");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static IEnumerable<(string File, string Unit, List<string> Steps)> WorkflowUnits()
    {
        var github = Path.Combine(TestPaths.RepoRoot, ".github");
        var workflows = Directory.EnumerateFiles(Path.Combine(github, "workflows"))
            .Where(file => file.EndsWith(".yml", StringComparison.Ordinal) || file.EndsWith(".yaml", StringComparison.Ordinal));
        foreach (var workflow in workflows)
        {
            var text = File.ReadAllText(workflow).Replace("\r\n", "\n", StringComparison.Ordinal);
            var jobsAt = text.IndexOf("\njobs:\n", StringComparison.Ordinal);
            if (jobsAt < 0)
                continue;
            foreach (var job in Regex.Split(text[jobsAt..], @"^  (?=[A-Za-z0-9_-]+:\s*$)", RegexOptions.Multiline).Skip(1))
                yield return (FormatPath(workflow), "job " + job[..job.IndexOf(':', StringComparison.Ordinal)], Steps(job));
        }

        foreach (var action in Directory.EnumerateFiles(Path.Combine(github, "actions"), "action.y*ml", SearchOption.AllDirectories))
            yield return (FormatPath(action), "composite action", Steps(File.ReadAllText(action).Replace("\r\n", "\n", StringComparison.Ordinal)));

        static List<string> Steps(string block) => Regex.Split(block, @"^(?=\s*- )", RegexOptions.Multiline).ToList();
    }

    private static string? ParseFromImageReference(string fromLine)
    {
        var tokens = fromLine.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // tokens[0] == "FROM"; skip option flags like --platform=...; the image ref is the next bare token.
        for (var i = 1; i < tokens.Length; i++)
        {
            if (tokens[i].StartsWith("--", StringComparison.Ordinal))
                continue;
            return tokens[i];
        }

        return null;
    }

    // A FROM may reference an earlier build stage by alias (e.g. `FROM build AS final`); such a
    // reference is a bare name with no registry path/tag and must not be digest-pinned.
    private static bool IsBuildStageReference(string imageRef)
    {
        return !imageRef.Contains('/', StringComparison.Ordinal) &&
               !imageRef.Contains(':', StringComparison.Ordinal) &&
               !imageRef.Contains('.', StringComparison.Ordinal);
    }

    // src/ only: those images ship. The dev Keycloak image under dev/ is a test-environment IdP on its vendor's user model.
    [Fact]
    public void WebPackages_RunNoInstallScripts_AreSignatureChecked_AndRoutineBumpsWaitAWeek()
    {
        string Read(params string[] path) => File.ReadAllText(Path.Combine([TestPaths.RepoRoot, .. path]));

        Assert.Contains("\nignore-scripts=true\n", "\n" + Read("web", ".npmrc").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("web/.npmrc", Read("src", "StarterApp.Api", "Dockerfile"), StringComparison.Ordinal);
        Assert.Contains("run: npm audit signatures", Read(".github", "workflows", "ci.yml"), StringComparison.Ordinal);
        var npm = Read(".github", "dependabot.yml").Split("package-ecosystem: \"npm\"")[1];
        Assert.Matches(@"cooldown:\s+default-days: 7\b", npm);
    }

    [Fact]
    public void ShippingDockerfiles_MustRunTheFinalStageAsNonRoot()
    {
        var failures = new List<string>();
        var dockerfiles = EnumerateDockerfiles()
            .Where(file => Path.GetRelativePath(TestPaths.RepoRoot, file).StartsWith("src" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToList();

        foreach (var dockerfile in dockerfiles)
        {
            var finalStage = File.ReadLines(dockerfile)
                .Select(line => line.Trim())
                .Reverse()
                .TakeWhile(line => !line.StartsWith("FROM ", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var user = finalStage.FirstOrDefault(line => line.StartsWith("USER ", StringComparison.OrdinalIgnoreCase));
            if (user is null || user[5..].Trim() is "root" or "0" or "0:0")
                failures.Add($"{FormatPath(dockerfile)} runs its final stage as root; end it with USER $APP_UID.");
        }

        Assert.NotEmpty(dockerfiles);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // Whole repository, not src/: the Keycloak realm image lives under dev/, and a Dockerfile that
    // falls outside this scan keeps its base image unpinned with nothing failing to say so.
    private static IEnumerable<string> EnumerateDockerfiles()
    {
        return Directory.EnumerateFiles(TestPaths.RepoRoot, "Dockerfile", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(segment => segment is "bin" or "obj" or ".git" or ".claude"));
    }

    private static string FormatPath(string file)
    {
        return Path.GetRelativePath(TestPaths.RepoRoot, file);
    }
}
