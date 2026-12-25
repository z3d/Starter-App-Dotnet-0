namespace StarterApp.Tests.Conventions;

public class HousekeepingConventionTests : ConventionTestBase
{
    private static readonly Regex GlobalUsingDirectiveRegex = new(@"^global\s+using\s+(?<namespace>[A-Za-z_][A-Za-z0-9_.]*);$", RegexOptions.Compiled);
    private static readonly Regex EnumParseRegex = new(@"\bEnum\s*\.\s*(Try)?Parse\b", RegexOptions.Compiled);
    private static readonly Regex SimpleUsingDirectiveRegex = new(@"^using\s+(?<namespace>[A-Za-z_][A-Za-z0-9_.]*);$", RegexOptions.Compiled);

    [Fact]
    public void ProjectFiles_MustNotReferenceBinOrObjArtifacts()
    {
        var failures = new List<string>();

        foreach (var file in EnumerateProjectFiles())
        {
            var document = XDocument.Load(file, LoadOptions.SetLineInfo);
            foreach (var attribute in document.Descendants().Attributes())
            {
                if (!ReferencesBinOrObjArtifact(attribute.Value))
                    continue;

                var lineInfo = (IXmlLineInfo)attribute;
                failures.Add($"{FormatPath(file)}:{lineInfo.LineNumber} {attribute.Name} references '{attribute.Value}'. Use project/package references instead of build-output artifacts.");
            }

            foreach (var element in document.Descendants().Where(e => e.Name.LocalName == "HintPath"))
            {
                if (!ReferencesBinOrObjArtifact(element.Value))
                    continue;

                var lineInfo = (IXmlLineInfo)element;
                failures.Add($"{FormatPath(file)}:{lineInfo.LineNumber} HintPath references '{element.Value}'. Use project/package references instead of build-output artifacts.");
            }
        }

        Assert.True(failures.Count == 0,
            "Project files must not reference DLLs or generated files from bin/obj directories:\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void ProductionCode_MustNotUseRegionsXmlDocsOrHistoricalComments()
    {
        var failures = new List<string>();

        foreach (var file in EnumerateProductionSourceFiles())
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                var trimmed = line.TrimStart();

                if (trimmed.StartsWith("///", StringComparison.Ordinal))
                    failures.Add($"{FormatPath(file)}:{lineNumber} XML documentation comments are not used in app code; prefer clear names or a short // why-comment.");

                if (Regex.IsMatch(trimmed, @"^#\s*(region|endregion)\b", RegexOptions.IgnoreCase))
                    failures.Add($"{FormatPath(file)}:{lineNumber} regions hide structure; split or simplify the type instead.");

                if (Regex.IsMatch(trimmed, @"^//.*\b(HACK|TEMPORARY|WORKAROUND|LEGACY|REMOVE LATER)\b", RegexOptions.IgnoreCase))
                    failures.Add($"{FormatPath(file)}:{lineNumber} historical/workaround comments must be resolved or captured in issue/docs context.");

                if (Regex.IsMatch(trimmed, @"^//(?!/).*[(=].*[;{}]\s*$"))
                    failures.Add($"{FormatPath(file)}:{lineNumber} looks like commented-out code; delete it, git remembers.");
            }
        }

        Assert.True(failures.Count == 0,
            "Production code comment hygiene violations:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ProductionCode_MustNotSuppressAnalyzers()
    {
        var failures = new List<string>();
        var devSources = Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, "dev"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsInIgnoredDirectory(file));

        foreach (var file in EnumerateProductionSourceFiles().Concat(devSources))
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                var trimmed = line.TrimStart();

                if (Regex.IsMatch(trimmed, @"^#\s*pragma\s+warning\s+disable\b"))
                    failures.Add($"{FormatPath(file)}:{lineNumber} disables a diagnostic with a pragma.");

                if (Regex.IsMatch(trimmed, @"\[\s*(System\.Diagnostics\.CodeAnalysis\.)?SuppressMessage\b"))
                    failures.Add($"{FormatPath(file)}:{lineNumber} suppresses a diagnostic with an attribute.");
            }
        }

        Assert.True(failures.Count == 0,
            "Production code suppresses analyzers; if the rule is wrong, change its severity in .editorconfig with a stated reason:\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void ProductionCode_MustNotBranchOnTheDatabaseProvider()
    {
        var files = EnumerateProductionSourceFiles().ToList();
        Assert.NotEmpty(files);

        var failures = new List<string>();
        foreach (var file in files)
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                if (Regex.IsMatch(line, @"\bIs(Relational|InMemory)\s*\("))
                    failures.Add($"{FormatPath(file)}:{lineNumber} branches on the database provider.");
            }
        }

        Assert.True(failures.Count == 0,
            "Production code runs one path, the PostgreSQL one; a test that needs the database runs on the PostgreSQL fixture (docs/decisions/2026-12-11-handler-and-outbox-tests-run-on-postgresql.md):\n" +
            string.Join("\n", failures));
    }

    private static readonly Dictionary<string, string> AllowedNoWarn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1591"] = "GenerateDocumentationFile is on for the OpenAPI descriptions, and app code carries no XML docs.",
        ["ASPIREAZURE002"] = "PublishAsAzureContainerAppJob is evaluation-only and the only way to publish the migrator as a job.",
        ["ASPIREAZURE003"] = "The virtual network and private endpoint APIs are evaluation-only and the only way to give the published database a private path.",
    };

    [Fact]
    public void ProjectFiles_SilenceOnlyListedDiagnostics()
    {
        var found = EnumerateProjectFiles()
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"<NoWarn>(?<codes>[^<]*)</NoWarn>")
                .SelectMany(match => match.Groups["codes"].Value.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(code => code != "$(NoWarn)")
                .Select(code => (File: FormatPath(file), Code: code)))
            .ToList();

        var unlisted = found.Where(entry => !AllowedNoWarn.ContainsKey(entry.Code)).Select(entry => $"{entry.File} silences {entry.Code}");
        var stale = AllowedNoWarn.Keys.Where(code => !found.Any(entry => string.Equals(entry.Code, code, StringComparison.OrdinalIgnoreCase)))
            .Select(code => $"{code} is allowed but no project silences it; remove it from AllowedNoWarn");
        var failures = unlisted.Concat(stale).ToList();

        Assert.True(failures.Count == 0,
            "A project-wide NoWarn hides a diagnostic from the pragma check; list it with its reason in AllowedNoWarn, or change the rule's severity in .editorconfig:\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void ProductionLogs_MustNotWriteRawBodyPlaceholders()
    {
        var failures = new List<string>();

        foreach (var file in EnumerateProductionSourceFiles())
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                // Tripwire, not a sound guard: a determined rename evades a token scan. The
                // sink logs through the {RedactedPayload} token (self-describing: the value has
                // passed JsonPayloadRedactor), so any reappearance of the raw-sounding tokens
                // is either a new unredacted log site or a misleading rename — both rejected.
                if (line.Contains("{Body}", StringComparison.Ordinal) || line.Contains("{Payload}", StringComparison.Ordinal))
                    failures.Add($"{FormatPath(file)}:{lineNumber} raw Body/Payload placeholders must not be written to logs; archive full payloads and log redacted payloads only (use {{RedactedPayload}} for redactor output).");
            }
        }

        Assert.True(failures.Count == 0,
            "Production logs must not write raw body placeholders:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ProductionCode_ReadsAnEnumByName_NeverWithEnumParse()
    {
        const string reader = "EnumNamesMiddleware.cs";
        var parses = EnumerateProductionSourceFiles()
            .SelectMany(file => File.ReadLines(file).Select((line, index) => (file, line, number: index + 1)))
            .Where(found => EnumParseRegex.IsMatch(found.line) && !found.line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .ToList();

        Assert.True(parses.Any(found => Path.GetFileName(found.file) == reader),
            $"{reader} no longer parses an enum, so this scan may see nothing; point it at the strict reader.");

        var failures = parses
            .Where(found => Path.GetFileName(found.file) != reader)
            .Select(found => $"{FormatPath(found.file)}:{found.number}")
            .ToList();

        Assert.True(failures.Count == 0,
            "Enum.TryParse and Enum.Parse read a number, a number in a string and a comma list, OR'd into one value, as well as a name. " +
            "Read an enum from text with EnumName.Read (a name in any case), EnumName.ReadExact or EnumName.TryReadExact (the name as written), or EnumNamesMiddleware.TryReadName:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void SourceFiles_MustNotRepeatProjectGlobalUsings()
    {
        var failures = new List<string>();

        foreach (var projectDirectory in EnumerateProjectDirectories())
        {
            var globalUsingsPath = Path.Combine(projectDirectory, "GlobalUsings.cs");
            if (!File.Exists(globalUsingsPath))
                continue;

            var globalNamespaces = ReadGlobalUsingNamespaces(globalUsingsPath)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var file in Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories)
                         .Where(file => !IsInIgnoredDirectory(file))
                         .Where(file => !Path.GetFileName(file).Equals("GlobalUsings.cs", StringComparison.Ordinal)))
            {
                var lineNumber = 0;
                foreach (var line in File.ReadLines(file))
                {
                    lineNumber++;
                    if (!TryParseSimpleUsingDirective(line, out var usingNamespace))
                        continue;

                    if (globalNamespaces.Contains(usingNamespace))
                        failures.Add($"{FormatPath(file)}:{lineNumber} '{usingNamespace}' is already in {FormatPath(globalUsingsPath)}. Remove the local using directive.");
                }
            }
        }

        Assert.True(failures.Count == 0,
            "Source files must rely on project GlobalUsings.cs for globally imported namespaces:\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void ConventionTestFiles_MustUseGlobalUsings()
    {
        var conventionRoot = Path.Combine(TestPaths.RepoRoot, "tests", "StarterApp.Tests", "Conventions");
        var failures = new List<string>();

        foreach (var file in Directory.EnumerateFiles(conventionRoot, "*.cs", SearchOption.AllDirectories)
                     .Where(file => !IsInIgnoredDirectory(file)))
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                if (IsUsingDirective(line))
                    failures.Add($"{FormatPath(file)}:{lineNumber} move this using directive to tests/StarterApp.Tests/GlobalUsings.cs.");
            }
        }

        Assert.True(failures.Count == 0,
            "Convention tests share one import surface. Add convention-test imports to GlobalUsings.cs instead of individual files:\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void AppHost_MustRunFunctionsWithAzureFunctionsRuntimeContainer()
    {
        var root = TestPaths.RepoRoot;
        var appHostProgram = File.ReadAllText(Path.Combine(root, "dev", "StarterApp.AppHost", "Program.cs"));
        var functionsDockerfile = File.ReadAllText(Path.Combine(root, "src", "StarterApp.Functions", "Dockerfile"));

        Assert.Contains("AddDockerfile(\"functions\"", appHostProgram);
        Assert.Contains("IResourceWithAzureFunctionsConfig", appHostProgram);
        Assert.Contains("AzureWebJobsStorage", appHostProgram);
        Assert.Contains("servicebus", appHostProgram);
        Assert.Contains("ConnectionStrings__payloadarchive", appHostProgram);
        Assert.Contains("FROM mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0", functionsDockerfile);
        // A registry build that scans the file for base images cannot read a FROM with options, and fails.
        Assert.DoesNotContain("FROM --platform", functionsDockerfile);
        Assert.Contains("dotnet publish src/StarterApp.Functions/StarterApp.Functions.csproj -c Release -o /app/publish", functionsDockerfile);
        Assert.DoesNotContain("--no-restore", functionsDockerfile);
    }

    [Fact]
    public void AspireHostingPackages_MustShareOneVersion_AndTheAppHostUsesThePlainSdk()
    {
        var root = TestPaths.RepoRoot;
        var versions = XDocument.Load(Path.Combine(root, "Directory.Packages.props")).Descendants()
            .Where(element => element.Name.LocalName == "PackageVersion")
            .Where(element => ((string?)element.Attribute("Include"))?.StartsWith("Aspire.Hosting.", StringComparison.Ordinal) == true)
            .Select(element => (string?)element.Attribute("Version"))
            .Distinct()
            .ToList();

        Assert.Single(versions);

        var appHostProject = XDocument.Load(Path.Combine(root, "dev", "StarterApp.AppHost", "StarterApp.AppHost.csproj"));
        Assert.Equal("Microsoft.NET.Sdk", (string?)appHostProject.Root?.Attribute("Sdk"));
        Assert.DoesNotContain(appHostProject.Descendants(), element => element.Name.LocalName == "Sdk");
        Assert.DoesNotContain(appHostProject.Descendants(), element => element.Name.LocalName == "ProjectReference");
    }

    [Fact]
    public void AspireCli_IsPinnedAtTheHostingVersion_AndTheAppHostRunsThatVersion()
    {
        var root = TestPaths.RepoRoot;
        var hostingVersion = XDocument.Load(Path.Combine(root, "Directory.Packages.props")).Descendants()
            .Where(element => element.Name.LocalName == "PackageVersion")
            .Single(element => (string?)element.Attribute("Include") == "Aspire.Hosting.AppHost")
            .Attribute("Version")!.Value;

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, ".config", "dotnet-tools.json")));
        var cli = manifest.RootElement.GetProperty("tools").GetProperty("aspire.cli");
        Assert.Equal(hostingVersion, cli.GetProperty("version").GetString());
        Assert.False(cli.GetProperty("rollForward").GetBoolean());

        var appHostProject = XDocument.Load(Path.Combine(root, "dev", "StarterApp.AppHost", "StarterApp.AppHost.csproj"));
        var invocationMode = appHostProject.Descendants().Single(element => element.Name.LocalName == "AspireCliInvocationMode");
        Assert.Equal("DnxPinned", invocationMode.Value);
    }

    [Fact]
    public void EveryProject_RestoresFromALockFile_ThatNamesNoRuntime()
    {
        var projects = new[] { "src", "dev", "tests" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, folder), "*.csproj", SearchOption.AllDirectories))
            .Where(file => !IsInIgnoredDirectory(file))
            .ToList();
        Assert.Contains(projects, project => project.EndsWith("StarterApp.AppHost.csproj", StringComparison.Ordinal));

        foreach (var project in projects)
        {
            Assert.DoesNotContain(XDocument.Load(project).Descendants(), element => element.Name.LocalName == "RestorePackagesWithLockFile");
            var lockFile = Path.Combine(Path.GetDirectoryName(project)!, "packages.lock.json");
            Assert.True(File.Exists(lockFile), $"{FormatPath(project)} has no packages.lock.json beside it.");
            using var locked = JsonDocument.Parse(File.ReadAllText(lockFile));
            Assert.All(locked.RootElement.GetProperty("dependencies").EnumerateObject(), target =>
                Assert.DoesNotContain('/', target.Name));
        }
    }

    [Fact]
    public void PostgresImage_MustBeTheSameEverywhereItIsNamed()
    {
        string[] files =
        [
            ".github/actions/pull-postgres/action.yml",
            "dast/run-dast.sh",
            "tests/k6/run-perf.sh",
            "web/e2e/run-e2e.sh",
            "tests/StarterApp.Tests/Integration/TestFixture.cs",
        ];

        var named = files
            .SelectMany(file => Regex.Matches(File.ReadAllText(Path.Combine(TestPaths.RepoRoot, file)), @"postgres:[0-9][\w.-]*")
                .Select(match => (File: file, Image: match.Value)))
            .ToList();

        Assert.All(files, file => Assert.Contains(named, entry => entry.File == file));

        var appHost = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "dev", "StarterApp.AppHost", "PostgresVersion.cs"));
        var tag = Regex.Match(appHost, "ImageTag = \"(?<value>[^\"]+)\"").Groups["value"].Value;
        var azureServer = Regex.Match(appHost, @"PostgreSqlFlexibleServerVersion\.(?<value>\w+);").Groups["value"].Value;
        var azureMajor = azureServer == "Sixteen" ? "16" : azureServer.Replace("Ver", "", StringComparison.Ordinal);
        Assert.StartsWith(azureMajor + "-", tag, StringComparison.Ordinal);
        named.Add(("dev/StarterApp.AppHost/PostgresVersion.cs", "postgres:" + tag));
        Assert.True(
            named.Select(entry => entry.Image).Distinct(StringComparer.Ordinal).Count() == 1,
            "The tests, the local stack and the Azure server run one PostgreSQL version: " + string.Join(", ", named.Select(entry => $"{entry.File} {entry.Image}").Distinct()));
    }

    // src/ is what deploys, dev/ is local orchestration, tests/ is the suites. The split only means
    // something if the dependency runs one way: a reference pointing back into dev/ or tests/ would
    // put the Aspire host or a test fixture in a published image.
    [Fact]
    public void ShippingProjects_MustNotReferenceDevOrTestProjects()
    {
        var srcRoot = Path.Combine(TestPaths.RepoRoot, "src");
        var offenders = new List<string>();

        foreach (var projectFile in Directory.EnumerateFiles(srcRoot, "*.csproj", SearchOption.AllDirectories)
                     .Where(file => !IsInIgnoredDirectory(file)))
        {
            var references = XDocument.Load(projectFile).Descendants()
                .Where(element => element.Name.LocalName == "ProjectReference")
                .Select(element => (string?)element.Attribute("Include"))
                .Where(include => !string.IsNullOrWhiteSpace(include))
                .Select(include => include!.Replace('\\', '/'));

            foreach (var reference in references)
            {
                var resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectFile)!, reference));
                if (!resolved.StartsWith(srcRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    offenders.Add($"{FormatPath(projectFile)} -> {reference}");
            }
        }

        Assert.True(offenders.Count == 0,
            "A project under src/ may only reference other projects under src/. Offending references:" +
            Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    // Every project in the repository, not just src/: the two test projects live under tests/
    // and still carry GlobalUsings.cs files this rule must cover.
    private static IEnumerable<string> EnumerateProjectDirectories()
    {
        foreach (var projectFile in Directory.EnumerateFiles(TestPaths.RepoRoot, "*.csproj", SearchOption.AllDirectories)
                     .Where(file => !IsInIgnoredDirectory(file)))
        {
            var projectDirectory = Path.GetDirectoryName(projectFile);
            if (projectDirectory != null)
                yield return projectDirectory;
        }
    }

    [Fact]
    public void SourceFiles_MustBelongToAProject()
    {
        // A merge from another tree can leave a file at that tree's path, in a folder no project compiles: it builds and passes while checking nothing.
        var strays = new[] { "src", "tests", "dev" }
            .Select(folder => Path.Combine(TestPaths.RepoRoot, folder))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .Where(file => !IsInIgnoredDirectory(file))
            .Where(file => !HasProjectAbove(Path.GetDirectoryName(file)!))
            .Select(FormatPath)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        Assert.True(strays.Count == 0,
            "Every C# file must sit under a folder with a project file; these are compiled by nothing (delete them, or move them into a project):\n" +
            string.Join("\n", strays));

        static bool HasProjectAbove(string directory)
        {
            for (var current = new DirectoryInfo(directory); current is not null && current.FullName.Length >= TestPaths.RepoRoot.Length; current = current.Parent)
            {
                if (current.EnumerateFiles("*.csproj").Any())
                    return true;
            }

            return false;
        }
    }

    [Fact]
    public void TestSourcesThatReadIl_MustWalkOnInstructionBoundaries()
    {
        // A raw for-loop over GetILAsByteArray() reads operand bytes as opcodes; a false hit skips
        // the next four bytes and can hide a genuine call from a negative assertion, so the test
        // passes having checked nothing. IlInstructionWalker.Walk is the only sanctioned scan
        // (testing-strategy skill: "never hand-roll a raw IL byte loop").
        var testSources = Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsInIgnoredDirectory(file))
            .Where(file => !file.EndsWith("IlInstructionWalker.cs", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("GetILAsByteArray", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(testSources);

        var violations = testSources
            .Where(file => !File.ReadAllText(file).Contains("IlInstructionWalker.Walk", StringComparison.Ordinal))
            .Select(FormatPath)
            .ToList();

        Assert.True(violations.Count == 0,
            "Test sources that read IL bytes must scan them through IlInstructionWalker.Walk:\n" + string.Join("\n", violations));
    }

    private static IEnumerable<string> EnumerateProjectFiles()
    {
        var root = TestPaths.RepoRoot;
        return Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                           file.EndsWith(".props", StringComparison.OrdinalIgnoreCase) ||
                           file.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            .Where(file => !IsInIgnoredDirectory(file));
    }

    private static IEnumerable<string> EnumerateProductionSourceFiles()
    {
        // src/ holds only shipping code since the test projects moved to tests/.
        return Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsInIgnoredDirectory(file));
    }

    private static IEnumerable<string> ReadGlobalUsingNamespaces(string globalUsingsPath)
    {
        foreach (var line in File.ReadLines(globalUsingsPath))
        {
            var match = GlobalUsingDirectiveRegex.Match(line.TrimStart('\uFEFF'));
            if (match.Success)
                yield return match.Groups["namespace"].Value;
        }
    }

    private static bool TryParseSimpleUsingDirective(string line, out string usingNamespace)
    {
        usingNamespace = string.Empty;
        var match = SimpleUsingDirectiveRegex.Match(line);
        if (!match.Success)
            return false;

        usingNamespace = match.Groups["namespace"].Value;
        return true;
    }

    private static bool IsUsingDirective(string line)
    {
        return line.StartsWith("using ", StringComparison.Ordinal) &&
               !line.StartsWith("using var ", StringComparison.Ordinal) &&
               !line.StartsWith("using (", StringComparison.Ordinal);
    }

    private static bool ReferencesBinOrObjArtifact(string value)
    {
        var normalized = value.Replace('\\', '/');
        return Regex.IsMatch(normalized, @"(^|/)(bin|obj)/", RegexOptions.IgnoreCase);
    }

    private static bool IsInIgnoredDirectory(string file)
    {
        var relative = Path.GetRelativePath(TestPaths.RepoRoot, file)
            .Replace(Path.DirectorySeparatorChar, '/')
            .Replace(Path.AltDirectorySeparatorChar, '/');

        // .claude holds gitignored sibling worktrees (AGENTS.md, "Working alongside other
        // sessions"); another agent's uncommitted branch must not decide this branch's verdict.
        return relative.Split('/')
            .Any(segment => segment is "bin" or "obj" or ".git" or ".claude");
    }

    private static string FormatPath(string file)
    {
        return Path.GetRelativePath(TestPaths.RepoRoot, file);
    }
}
