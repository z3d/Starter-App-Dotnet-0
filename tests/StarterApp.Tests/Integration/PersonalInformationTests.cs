using Dapper;

namespace StarterApp.Tests.Integration;

/// <summary>
/// docs/PERSONAL-INFORMATION.md is two lists: every column that says something about a person, with the law or the job it is stored for, and every column
/// that says nothing about anybody. A column on neither fails here, whatever it is called, so that somebody asks before it is stored. The document is the project's; this test is the template's.
/// </summary>
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed partial class PersonalInformationTests(ApiTestFixture fixture)
{
    private const string SecondList = "## Columns that say nothing about anybody";
    private static readonly string List = Path.Combine(TestPaths.RepoRoot, "docs", "PERSONAL-INFORMATION.md");

    [Fact]
    public async Task EveryColumnStored_IsAboutAPersonWithItsReason_OrSaysNothingAboutAnybody()
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        // A partition has its parent's columns.
        var stored = (await connection.QueryAsync<string>("""
            SELECT n.nspname || '.' || c.relname || '.' || a.attname
            FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p', 'm') AND NOT c.relispartition AND a.attnum > 0 AND NOT a.attisdropped
              AND n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'
            """)).ToHashSet(StringComparer.Ordinal);
        Assert.True(stored.Count > 20);

        using var scope = fixture.Services.CreateScope();
        var contexts = typeof(IApplicationMarker).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(DbContext)) && !type.IsAbstract).Select(scope.ServiceProvider.GetService).OfType<DbContext>();
        foreach (var property in contexts.SelectMany(context => context.Model.GetEntityTypes()).SelectMany(entity => entity.GetProperties()).Where(property => property.GetColumnType() is "json" or "jsonb"))
            stored.UnionWith(Inside(property.ClrType, $"{property.DeclaringType.GetSchema() ?? "public"}.{property.DeclaringType.GetTableName()}.{property.GetColumnName()}", []));

        var wrong = Wrong(stored, await File.ReadAllTextAsync(List));
        Assert.True(wrong.Count == 0, "docs/PERSONAL-INFORMATION.md:\n" + string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("a.people.name a.people.id", "")]
    [InlineData("a.people.name a.people.id a.people.kind", "a.people.kind: on neither list. Does it say something about somebody? If so, is there a law that asks for it, or a job that cannot be done without it? If not, do not store it")]
    [InlineData("a.people.name", "a.people.id: on a list, and not stored")]
    [InlineData("a.people.id", "a.people.name: on a list, and not stored")]
    [InlineData("a.people.name a.people.id a.people.why", "a.people.why: no reason is given")]
    [InlineData("a.people.name a.people.id a.people.twice", "a.people.twice: on both lists, or twice on one")]
    public void AColumn_IsOnOneList_Once_AndHasAReason(string stored, string wrong)
    {
        string When(string said, string then) => stored.Contains(said, StringComparison.Ordinal) ? then : "";
        var list = $"""
            | Stored | Why |
            |---|---|
            | `a.people.name`{When("twice", " `a.people.twice`")} | Nobody can be rung without one |
            {When("why", "| `a.people.why` | Needed |")}
            {SecondList}
            | Table | Columns |
            |---|---|
            | `a.people` | `id`{When("twice", " `twice`")} |
            """;
        Assert.Equal(wrong, string.Join('\n', Wrong(stored.Split(' '), list)));
    }

    [Fact]
    public void WhatAJsonColumnHolds_IsReadToo_AtAnyDepth() =>
        Assert.Equal(["a.homes.seen.day", "a.homes.seen.people.callsHerself", "a.homes.seen.people.children.callsHerself"], Inside(typeof(Seen), "a.homes.seen", []).Order(StringComparer.Ordinal));

    private sealed record Seen(DateOnly Day, List<Somebody> People);

    private sealed record Somebody(string CallsHerself, Somebody[] Children);

    // Each field as schema.table.column.field. A person inside a person is read once more and no deeper.
    private static IEnumerable<string> Inside(Type type, string path, Type[] above)
    {
        var held = type.IsArray ? type.GetElementType()! : type.IsGenericType && type.GetGenericArguments() is [.., var element] ? element : type;
        if (held.Namespace?.StartsWith("StarterApp", StringComparison.Ordinal) != true || held.IsEnum)
            return above.Length == 0 ? [] : [path];
        if (above.Count(type => type == held) > 1)
            return [];
        return held.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(field => field.GetIndexParameters().Length == 0)
            .SelectMany(field => Inside(field.PropertyType, $"{path}.{JsonNamingPolicy.CamelCase.ConvertName(field.Name)}", [.. above, held]));
    }

    private static List<string> Wrong(IReadOnlyCollection<string> stored, string document)
    {
        var parts = document.Split(SecondList);
        Assert.Equal(2, parts.Length);
        var about = Rows(parts[0]).SelectMany(row => Name().Matches(row.First).Select(name => (Column: name.Groups[1].Value, Reason: row.Second))).ToList();
        var nobody = Rows(parts[1]).SelectMany(row => Name().Matches(row.Second).Select(name => $"{Name().Match(row.First).Groups[1].Value}.{name.Groups[1].Value}")).ToList();
        var listed = about.Select(entry => entry.Column).Concat(nobody).ToList();

        return [.. stored.Except(listed).Select(column => $"{column}: on neither list. Does it say something about somebody? If so, is there a law that asks for it, or a job that cannot be done without it? If not, do not store it")
            .Concat(listed.Except(stored).Select(column => $"{column}: on a list, and not stored"))
            .Concat(listed.GroupBy(column => column, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => $"{group.Key}: on both lists, or twice on one"))
            .Concat(about.Where(entry => entry.Reason.Length < 15).Select(entry => $"{entry.Column}: no reason is given"))
            .Order(StringComparer.Ordinal)];
    }

    private static IEnumerable<(string First, string Second)> Rows(string part) =>
        part.Split('\n').Select(line => Row().Match(line)).Where(row => row.Success).Select(row => (row.Groups[1].Value, row.Groups[2].Value.Trim()));

    [GeneratedRegex(@"^\| *(`[^|]*)\|([^|]*)\|")]
    private static partial Regex Row();

    [GeneratedRegex(@"`([\w.]+)`")]
    private static partial Regex Name();
}
