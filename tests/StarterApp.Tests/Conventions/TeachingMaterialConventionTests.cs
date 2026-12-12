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
        ["IIntegrationEvent"] = "the recorded decisions name it to say there is no such interface",
        ["CustomerValue"] = "model-shapes names it to say a parallel value and entity pair is not made",
        ["CustomerEntity"] = "model-shapes names it to say a parallel value and entity pair is not made",
        ["ValidateOrderStatusFilter"] = "endpoint-patterns' example of an endpoint filter; the API has none",
        ["MyCustomConvention"] = "convention-authoring's example of a custom convention",
        ["Aspire.AppHost.Sdk"] = "technology-stack names the obsolete SDK to say the AppHost does not use it",
        ["WithConfigurationFile"] = "Aspire's, named to say never to use it, so nothing here references it",
        ["WithConfiguration"] = "Aspire's, named to say never to use it, so nothing here references it",
        ["DefaultConnection"] = "a connection string's name, read from configuration as a string",
        ["PreToolUse"] = "a Claude Code hook event, named in .claude/settings.json",
        ["docs/template-commit.txt"] = "the record a derived project writes; the template has none",
        ["web/test-results/presenter-failure.png"] = "written by a failed browser run, never tracked",
    };

    private static readonly Regex Backticked = new("`([^`\\s]+)`", RegexOptions.CultureInvariant);

    private static readonly Regex SlashPath = new(@"^[\w.-]+(/[\w.-]+)*/?$", RegexOptions.CultureInvariant);

    private static readonly Regex PathLike = new(
        @"^[\w./-]*\w\.(cs|md|sh|json|yml|csproj)$", RegexOptions.CultureInvariant);

    private static readonly Regex CodeLike = new(@"^[\w.<>,\[\]()?]+$", RegexOptions.CultureInvariant);

    // `<App>.Domain`, `I<Name>Reads`, `Types_MustNot...` and `NNNN_Expand_Name.sql` are patterns for a name, not names.
    private static readonly Regex Placeholder = new(@"(^|[^\w])<\w+>|<\w+>\w|\.\.\.|NNNN", RegexOptions.CultureInvariant);

    private static readonly Regex PascalName = new(@"(?<![\w$])[A-Z][A-Za-z0-9_]*(?![\w$])", RegexOptions.CultureInvariant);

    private static readonly Regex Fence = new(@"^\s*(```|~~~)\s*([\w#+-]*)", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> CodeLanguages = new(StringComparer.OrdinalIgnoreCase) { "", "csharp", "cs", "c#" };

    private static readonly Regex CommentsAndStrings = new(
        @"//[^\n]*|/\*.*?\*/|""""""(?s:.*?)""""""|@""(?:[^""]|"""")*""|\$?""(?:[^""\\\n]|\\.)*""|'(?:[^'\\\n]|\\.)'",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.Ordinal)
    {
        "bin", "obj", "node_modules", ".git", "dist", "TestResults", "playwright-report", "test-results",
    };

    // Another assembly's member resolves a name only where it is called or compound (`.Order(`, `AsNoTracking`), never a bare `Order`.
    internal sealed record KnownNames(IReadOnlySet<string> Anywhere, IReadOnlySet<string> AsMember);

    internal static List<string> StaleReferences(string repoRoot, KnownNames known, IReadOnlySet<string>? deletedTypeNames = null)
    {
        var files = RepositoryFiles(repoRoot)
            .Where(file => deletedTypeNames is null || !deletedTypeNames.Contains(Path.GetFileNameWithoutExtension(file)))
            .ToList();
        var fileNames = files.Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var directoryNames = RepositoryDirectories(repoRoot).Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var names = files.Where(file => file.EndsWith(".cs", StringComparison.Ordinal))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Concat(known.Anywhere)
            .ToHashSet(StringComparer.Ordinal);
        var members = known.AsMember;

        var stale = new List<string>();
        foreach (var file in TeachingFiles(repoRoot))
        {
            var relative = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            var (prose, code) = SplitFences(File.ReadAllText(file));

            foreach (var token in Backticked.Matches(prose).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal))
            {
                if (Illustrative.ContainsKey(token) || fileNames.Contains(token) || (token.Contains('.', StringComparison.Ordinal) && members.Contains(token)))
                    continue;

                if (Placeholder.IsMatch(token))
                    continue;

                if (token.TrimEnd('/').Contains('/', StringComparison.Ordinal) && SlashPath.IsMatch(token) && directoryNames.Contains(token.Split('/')[0]))
                {
                    if (!PathExists(repoRoot, Path.GetDirectoryName(file)!, token.TrimEnd('/')))
                        stale.Add($"{relative}: `{token}`");
                    continue;
                }

                if (PathLike.IsMatch(token))
                {
                    if (!fileNames.Contains(token) && !(token.EndsWith(".cs", StringComparison.Ordinal) && names.Contains(token[..^3])))
                        stale.Add($"{relative}: `{token}`");
                    continue;
                }

                if (!CodeLike.IsMatch(token))
                    continue;

                if (UnknownNames(token, names, members).Any())
                    stale.Add($"{relative}: `{token}`");
            }

            foreach (var name in UnknownNames(CommentsAndStrings.Replace(code, " "), names, members).Distinct(StringComparer.Ordinal))
                stale.Add($"{relative}: {name} in a code block");
        }

        return stale;
    }

    internal static IEnumerable<string> TeachingFiles(string repoRoot) => TeachingFolders
        .Select(folder => Path.Combine(repoRoot, folder))
        .Where(Directory.Exists)
        .SelectMany(folder => Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories))
        .Order(StringComparer.Ordinal);

    // A name with a lower-case letter, so `GET`, `T` and `HIGH` are not read as types.
    private static IEnumerable<string> UnknownNames(string text, HashSet<string> names, IReadOnlySet<string> members) => PascalName.Matches(text)
        .Where(match => match.Value.Any(char.IsLower))
        .Where(match => !Illustrative.ContainsKey(match.Value) && !names.Contains(match.Value) && !names.Contains(match.Value + "Attribute"))
        .Where(match => !(members.Contains(match.Value) && (IsCompound(match.Value) || IsMemberUse(text, match))))
        .Select(match => match.Value);

    private static readonly Regex Compound = new("^[A-Z][a-z0-9_]+[A-Z]", RegexOptions.CultureInvariant);

    private static bool IsCompound(string name) => Compound.IsMatch(name);

    private static readonly Regex Call = new(@"\G(<[^()\n]*>)?\(", RegexOptions.CultureInvariant);

    private static readonly Regex NewBefore = new(@"\bnew\s+$", RegexOptions.CultureInvariant);

    private static bool IsMemberUse(string text, Match match) =>
        (match.Index > 0 && text[match.Index - 1] == '.') ||
        (Call.IsMatch(text, match.Index + match.Length) && !NewBefore.IsMatch(text[Math.Max(0, match.Index - 8)..match.Index]));

    // Fenced blocks in C# or with no language are code; a shell, SQL or settings block is neither checked nor prose.
    private static (string Prose, string Code) SplitFences(string markdown)
    {
        var prose = new System.Text.StringBuilder();
        var code = new System.Text.StringBuilder();
        string? open = null;
        var checkedBlock = false;
        foreach (var line in markdown.Split('\n'))
        {
            var fence = Fence.Match(line);
            if (open is null && fence.Success)
            {
                open = fence.Groups[1].Value;
                checkedBlock = CodeLanguages.Contains(fence.Groups[2].Value);
                continue;
            }

            if (open is not null && fence.Success && fence.Groups[1].Value == open && fence.Groups[2].Value.Length == 0)
            {
                open = null;
                continue;
            }

            if (open is null)
                prose.Append(line).Append('\n');
            else if (checkedBlock)
                code.Append(line).Append('\n');
        }

        return (prose.ToString(), code.ToString());
    }

    // A path is from the repository root, or from the teaching file's own folder for a link beside it; a partial path fails even when the file exists.
    private static bool PathExists(string repoRoot, string fileDirectory, string token) =>
        new[] { Path.Combine(repoRoot, token), Path.Combine(fileDirectory, token) }.Any(path => File.Exists(path) || Directory.Exists(path));

    private static IEnumerable<string> RepositoryDirectories(string root) =>
        Directory.EnumerateDirectories(root).Where(child => !SkippedDirectories.Contains(Path.GetFileName(child)))
            .SelectMany(child => RepositoryDirectories(child).Prepend(child));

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

    internal sealed record BuiltType(string Name, string Namespace, IReadOnlyList<string> Names, IReadOnlyList<string> Members);

    // The rule fixtures under Conventions.Synthetic* copy the sample's names on purpose, so a derived project's tests still have a Customer.
    private static bool IsRuleFixture(string ns) =>
        ns.Split('.').Any(part => part.StartsWith("Synthetic", StringComparison.Ordinal)) && ns.Split('.').Contains("Conventions");

    internal static readonly Lazy<IReadOnlyList<BuiltType>> RepositoryTypes = new(() =>
        AssemblyFiles().Where(IsRepositoryAssembly).SelectMany(ReadTypes).Where(type => !IsRuleFixture(type.Namespace)).ToList());

    private static readonly Lazy<IReadOnlyList<BuiltType>> OtherTypes = new(() =>
        AssemblyFiles().Where(path => !IsRepositoryAssembly(path)).SelectMany(ReadTypes).ToList());

    internal static KnownNames Known(IEnumerable<BuiltType> repositoryTypes, IEnumerable<string> sourceNames, IReadOnlySet<string>? deletedTypeNames = null)
    {
        var anywhere = OtherTypes.Value.SelectMany(type => type.Names).ToHashSet(StringComparer.Ordinal);
        anywhere.UnionWith(repositoryTypes.SelectMany(type => type.Names.Concat(type.Members))
            .Where(name => deletedTypeNames is null || !deletedTypeNames.Contains(name)));

        var asMember = OtherTypes.Value.SelectMany(type => type.Members).ToHashSet(StringComparer.Ordinal);
        asMember.UnionWith(sourceNames);
        return new KnownNames(anywhere, asMember);
    }

    // What this test project does not load: the AppHost and its tests (Aspire's API), and the build's own item, property and package names.
    internal static HashSet<string> SourceNames(string repoRoot)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in new[] { Path.Combine(repoRoot, "dev"), Path.Combine(repoRoot, "tests", AppHostTestsFolder) }
                     .Where(Directory.Exists)
                     .SelectMany(RepositoryFiles)
                     .Where(file => file.EndsWith(".cs", StringComparison.Ordinal)))
        {
            names.UnionWith(PascalName.Matches(CommentsAndStrings.Replace(File.ReadAllText(file), " ")).Select(match => match.Value));
        }

        foreach (var file in RepositoryFiles(repoRoot).Where(file => Path.GetExtension(file) is ".csproj" or ".props" or ".targets"))
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                names.Add(element.Name.LocalName);
                var parts = new[] { element.Attribute("Sdk")?.Value, element.Name.LocalName.StartsWith("Package", StringComparison.Ordinal) ? element.Attribute("Include")?.Value : null };
                names.UnionWith(parts.OfType<string>().SelectMany(value => value.Split(['.', '/'], StringSplitOptions.RemoveEmptyEntries)));
                names.UnionWith(parts.OfType<string>());
            }
        }

        return names;
    }

    private static string AppHostTestsFolder => typeof(TeachingMaterialConventionTests).Assembly.GetName().Name!.Split('.')[0] + ".AppHost.Tests";

    private static bool IsRepositoryAssembly(string path) =>
        Path.GetFileName(path).StartsWith(typeof(TeachingMaterialConventionTests).Assembly.GetName().Name!.Split('.')[0] + ".", StringComparison.Ordinal);

    private static IEnumerable<string> AssemblyFiles() => new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(object).Assembly.Location)!,
            Path.GetDirectoryName(typeof(HttpContext).Assembly.Location)!,
        }
        .Distinct(StringComparer.Ordinal)
        .SelectMany(directory => Directory.EnumerateFiles(directory, "*.dll"));

    private static IEnumerable<BuiltType> ReadTypes(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
        if (!pe.HasMetadata)
            return [];

        var reader = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        var types = new List<BuiltType>();
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            var name = reader.GetString(type.Name).Split('`')[0];
            if (name.Contains('<', StringComparison.Ordinal))
                continue;

            var declaring = type;
            while (declaring.GetDeclaringType() is { IsNil: false } outer)
                declaring = reader.GetTypeDefinition(outer);
            var ns = reader.GetString(declaring.Namespace);

            var fields = type.GetFields().Select(member => reader.GetString(reader.GetFieldDefinition(member).Name));
            var names = new List<string> { name };
            names.AddRange(ns.Split('.', StringSplitOptions.RemoveEmptyEntries));
            names.AddRange(type.GetGenericParameters().Select(parameter => reader.GetString(reader.GetGenericParameter(parameter).Name)));
            names.AddRange(type.GetMethods().SelectMany(member => reader.GetMethodDefinition(member).GetGenericParameters())
                .Select(parameter => reader.GetString(reader.GetGenericParameter(parameter).Name)));
            if (IsEnum(reader, type))
                names.AddRange(fields);

            var members = new List<string>();
            members.AddRange(type.GetMethods().Select(member => reader.GetString(reader.GetMethodDefinition(member).Name)));
            members.AddRange(type.GetProperties().Select(member => reader.GetString(reader.GetPropertyDefinition(member).Name)));
            members.AddRange(fields);
            members.AddRange(type.GetEvents().Select(member => reader.GetString(reader.GetEventDefinition(member).Name)));
            types.Add(new BuiltType(name, ns, Clean(names), Clean(members)));
        }

        return types;
    }

    private static List<string> Clean(IEnumerable<string> names) =>
        names.Where(part => !part.Contains('<', StringComparison.Ordinal) && !part.Contains('.', StringComparison.Ordinal)).Select(part => part.Split('`')[0]).ToList();

    private static bool IsEnum(System.Reflection.Metadata.MetadataReader reader, System.Reflection.Metadata.TypeDefinition type) =>
        type.BaseType.Kind == System.Reflection.Metadata.HandleKind.TypeReference &&
        reader.GetTypeReference((System.Reflection.Metadata.TypeReferenceHandle)type.BaseType) is var baseType &&
        reader.GetString(baseType.Name) == "Enum" && reader.GetString(baseType.Namespace) == "System";

    [Fact]
    public void TeachingMaterial_NamesOnlyCodeThatExists()
    {
        var stale = StaleReferences(TestPaths.RepoRoot, Known(RepositoryTypes.Value, SourceNames(TestPaths.RepoRoot)));

        Assert.True(stale.Count == 0,
            "These skills, rules, agents and exemplars name a type, member or file that is not in the repository or in an " +
            "assembly it runs with, in backticks or in a C# code block. In a derived project this is usually the pruned sample: " +
            "rewrite each file onto the project's own modules and code, so the material teaches what is here " +
            "(docs/DERIVATION-PRUNING.md). Name a type in backticks, never bare in prose, so this test can see it, and give a path from " +
            "the repository root (src/<App>.Application/Infrastructure/Worker, not Infrastructure/Worker) or from the teaching file's own " +
            "folder for a file beside it (reference/x.md). A name that is " +
            "illustrative on purpose goes in TeachingMaterialConventionTests.Illustrative with its reason:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void TheRule_BitesOnASyntheticTree()
    {
        var root = Directory.CreateTempSubdirectory("teaching-").FullName;
        try
        {
            var skill = Path.Combine(root, ".claude", "skills", "sample");
            Directory.CreateDirectory(skill);
            Directory.CreateDirectory(Path.Combine(root, "src", "Infrastructure"));
            Directory.CreateDirectory(Path.Combine(skill, "reference"));
            File.WriteAllText(Path.Combine(skill, "reference", "depth.md"), "");
            File.WriteAllText(Path.Combine(root, "src", "KeptHandler.cs"), "");
            File.WriteAllText(Path.Combine(root, "src", "Infrastructure", "Kept.cs"), "");
            File.WriteAllText(Path.Combine(skill, "SKILL.md"),
                "Copy `KeptHandler`, `src/KeptHandler.cs`, `KeptHandler.cs`, `SharedInterceptor` and `SharedInterceptor.cs`, not `GoneHandler`, " +
                "`src/GoneCommand.cs`, `GoneQuery.cs`, `GoneTests`, `GoneEndpoints.Map` or a bare `Persisted`, though `SharedInterceptor.Persisted` " +
                "and `AsPersistedCopy` are members. `ICommandHandler` is illustrative; `<Name>Module`, " +
                "`dotnet test`, `GET` and `Name:Key` are not names. `src/Infrastructure/`, `reference/depth.md` and `linux/amd64` pass; " +
                "`Infrastructure/Kept.cs`, given partly, and `Infrastructure/Gone` do not.\n\n" +
                "```csharp\n// GoneInComment\nvar kept = new KeptHandler(\"GoneInString\");\nmodelBuilder.Entity<GoneEntity>();\n```\n\n" +
                "```bash\nGoneInShell --flag\n```\n");

            Assert.Equal(
                [
                    ".claude/skills/sample/SKILL.md: `GoneHandler`",
                    ".claude/skills/sample/SKILL.md: `src/GoneCommand.cs`",
                    ".claude/skills/sample/SKILL.md: `GoneQuery.cs`",
                    ".claude/skills/sample/SKILL.md: `GoneTests`",
                    ".claude/skills/sample/SKILL.md: `GoneEndpoints.Map`",
                    ".claude/skills/sample/SKILL.md: `Persisted`",
                    ".claude/skills/sample/SKILL.md: `Infrastructure/Kept.cs`",
                    ".claude/skills/sample/SKILL.md: `Infrastructure/Gone`",
                    ".claude/skills/sample/SKILL.md: GoneEntity in a code block",
                ],
                StaleReferences(root, new KnownNames(
                    new HashSet<string>(["SharedInterceptor"], StringComparer.Ordinal),
                    new HashSet<string>(["Entity", "Map", "Persisted", "AsPersistedCopy"], StringComparer.Ordinal))));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TemplateOnlyFact]
    public void TheRule_ListsEveryTeachingFileThatNamesAPrunedType()
    {
        var deleted = RepositoryTypes.Value
            .Where(type => DerivationConventionTests.IsSampleTypeName(type.Name))
            .Select(type => type.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CustomerEndpoints", deleted);
        Assert.Contains("CreateOrderCommandHandler", deleted);

        var known = Known(RepositoryTypes.Value.Where(type => !deleted.Contains(type.Name)), SourceNames(TestPaths.RepoRoot), deleted);
        var listed = StaleReferences(TestPaths.RepoRoot, known, deleted)
            .Select(entry => entry[..entry.IndexOf(": ", StringComparison.Ordinal)])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        // "Order of work" is a heading in two skills, not the sample's type.
        var naming = new Regex(@"\b(" + string.Join("|", deleted.Select(Regex.Escape)) + @")\b", RegexOptions.CultureInvariant);
        var expected = TeachingFiles(TestPaths.RepoRoot)
            .Where(file => naming.IsMatch(File.ReadAllText(file).Replace("Order of work", "", StringComparison.Ordinal)))
            .Select(file => Path.GetRelativePath(TestPaths.RepoRoot, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(expected);
        Assert.True(expected.SequenceEqual(listed),
            "With the sample's types gone, the rule must list every teaching file that names one.\nNamed but not listed:\n" +
            string.Join("\n", expected.Except(listed)) + "\nListed but naming none:\n" + string.Join("\n", listed.Except(expected)));
        Assert.Contains(".claude/skills/api-design/SKILL.md", listed);
    }

    [TemplateOnlyFact]
    public void TheRule_ListsTheExemplarThatNamesAPrunedSupportCapability()
    {
        var pruned = new HashSet<string>(["IOwnerOnlyPolicy"], StringComparer.Ordinal);
        var known = Known(RepositoryTypes.Value.Where(type => !pruned.Contains(type.Name)), SourceNames(TestPaths.RepoRoot), pruned);

        Assert.Contains("docs/exemplars/command-handlers/README.md: `IOwnerOnlyPolicy`", StaleReferences(TestPaths.RepoRoot, known, pruned));
    }
}
