namespace StarterApp.Tests.Conventions;

public class TeachingMaterialConventionTests : ConventionTestBase
{
    internal static readonly string[] TeachingFolders =
    [
        Path.Combine(".claude", "skills"),
        Path.Combine(".claude", "rules"),
        Path.Combine(".claude", "agents"),
        Path.Combine("docs", "exemplars"),
    ];

    // Each is named on purpose and is not code in this repository.
    internal static readonly Dictionary<string, string> Illustrative = new(StringComparer.Ordinal)
    {
        ["FooCommand.cs"] = "the exemplar READMEs' placeholder for any command file",
        ["FooQuery.cs"] = "the exemplar READMEs' placeholder for any query file",
        ["src/X/Program.cs"] = "the editorconfig rule's placeholder for any project's root file",
        ["ICommandHandler"] = "cqrs-patterns names it to say there is no such interface",
        ["IQueryHandler"] = "cqrs-patterns names it to say there is no such interface",
    };

    private static readonly Regex Backticked = new("`([^`\\s]+)`", RegexOptions.CultureInvariant);

    private static readonly Regex PathLike = new(
        @"^[\w./-]*\w\.(cs|md|sh|json|yml|csproj)$", RegexOptions.CultureInvariant);

    private static readonly Regex TypeLike = new(
        "^[A-Z][A-Za-z0-9]*(Tests|Handler|Command|Query|Conventions|Interceptor|Fixture)$", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.Ordinal)
    {
        "bin", "obj", "node_modules", ".git", "dist", "TestResults", "playwright-report", "test-results",
    };

    internal static List<string> StaleReferences(string repoRoot, IReadOnlySet<string> knownTypeNames)
    {
        var files = RepositoryFiles(repoRoot).ToList();
        var fileNames = files.Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var typeNames = files.Where(file => file.EndsWith(".cs", StringComparison.Ordinal))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Concat(knownTypeNames)
            .ToHashSet(StringComparer.Ordinal);

        var stale = new List<string>();
        foreach (var file in TeachingFolders.Select(folder => Path.Combine(repoRoot, folder)).Where(Directory.Exists)
                     .SelectMany(folder => Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories))
                     .Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            foreach (var token in Backticked.Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal))
            {
                if (Illustrative.ContainsKey(token))
                    continue;

                var exists = PathLike.IsMatch(token) ? PathExists(repoRoot, Path.GetDirectoryName(file)!, token, fileNames, typeNames)
                    : !TypeLike.IsMatch(token) || typeNames.Contains(token);

                if (!exists)
                    stale.Add($"{relative}: `{token}`");
            }
        }

        return stale;
    }

    // The exemplar READMEs pin a handler type as `<Type>.cs`, the form their parser reads, though the handler shares its command's file.
    private static bool PathExists(string repoRoot, string fileDirectory, string token, HashSet<string> fileNames, HashSet<string> typeNames)
    {
        if (!token.Contains('/', StringComparison.Ordinal))
            return fileNames.Contains(token) || (token.EndsWith(".cs", StringComparison.Ordinal) && typeNames.Contains(token[..^3]));

        return File.Exists(Path.Combine(repoRoot, token)) || File.Exists(Path.Combine(fileDirectory, token));
    }

    private static IEnumerable<string> RepositoryFiles(string root)
    {
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var file in Directory.EnumerateFiles(directory))
                yield return file;
            foreach (var child in Directory.EnumerateDirectories(directory).Where(child => !SkippedDirectories.Contains(Path.GetFileName(child))))
                pending.Push(child);
        }
    }

    private static HashSet<string> BuiltTypeNames() => CoreProductionAssemblies
        .Append(typeof(TeachingMaterialConventionTests).Assembly)
        .SelectMany(assembly => assembly.GetTypes())
        .Select(type => type.Name.Split('`')[0])
        .ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void TeachingMaterial_NamesOnlyCodeThatExists()
    {
        var stale = StaleReferences(TestPaths.RepoRoot, BuiltTypeNames());

        Assert.True(stale.Count == 0,
            "These skills, rules, agents and exemplars name a type or file that is not in the repository. In a derived project " +
            "this is usually the pruned sample: rewrite each file onto the project's own modules and code, so the material " +
            "teaches what is here (docs/DERIVATION-PRUNING.md). A name that is illustrative on purpose goes in " +
            "TeachingMaterialConventionTests.Illustrative with its reason:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void TheRule_BitesOnASyntheticTree()
    {
        var root = Directory.CreateTempSubdirectory("teaching-").FullName;
        try
        {
            var skill = Path.Combine(root, ".claude", "skills", "sample");
            Directory.CreateDirectory(skill);
            Directory.CreateDirectory(Path.Combine(root, "src"));
            File.WriteAllText(Path.Combine(root, "src", "KeptHandler.cs"), "");
            File.WriteAllText(Path.Combine(skill, "SKILL.md"),
                "Copy `KeptHandler`, `src/KeptHandler.cs`, `KeptHandler.cs`, `SharedInterceptor` and `SharedInterceptor.cs`, not `GoneHandler`, " +
                "`src/GoneCommand.cs`, `GoneQuery.cs` or `GoneTests`. `ICommandHandler` is illustrative; `Customer` and `dotnet test` are not checked.");

            Assert.Equal(
                [
                    ".claude/skills/sample/SKILL.md: `GoneHandler`",
                    ".claude/skills/sample/SKILL.md: `src/GoneCommand.cs`",
                    ".claude/skills/sample/SKILL.md: `GoneQuery.cs`",
                    ".claude/skills/sample/SKILL.md: `GoneTests`",
                ],
                StaleReferences(root, new HashSet<string>(["SharedInterceptor"], StringComparer.Ordinal)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
