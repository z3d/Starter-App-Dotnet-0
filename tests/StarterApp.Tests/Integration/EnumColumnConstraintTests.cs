using Microsoft.AspNetCore.TestHost;
using StarterApp.Tests.Conventions;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class EnumColumnConstraintTests
{
    // A check on this one column alone, and proven for the rows already there.
    private const string ChecksSql = """
        SELECT n.nspname || '.' || c.relname || '.' || a.attname, pg_get_constraintdef(k.oid)
        FROM pg_constraint k
        JOIN pg_class c ON c.oid = k.conrelid
        JOIN pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.conkey[1]
        WHERE k.contype = 'c' AND k.convalidated AND cardinality(k.conkey) = 1
        """;

    private readonly ApiTestFixture _fixture;

    public EnumColumnConstraintTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task EveryTextColumnThatHoldsAnEnum_IsCheckedAgainstTheEnumsNames()
    {
        var columns = await EnumColumnsAsync();
        Assert.NotEmpty(columns);

        var failures = Failures(columns.Where(column => !EnumColumnsHeldNarrower.Reasons.ContainsKey(column.Column)), await ChecksAsync());

        Assert.True(failures.Count == 0,
            "A text column that holds an enum has a CHECK naming exactly the enum's names, or a number or a list can be stored in it. A new member drops the check and adds the longer one in the script that ships with it; a column that takes only some of the names on purpose goes in EnumColumnsHeldNarrower with the reason:\n" + string.Join("\n", failures));
    }

    [Fact]
    public async Task EveryColumnListedAsNarrower_HasACheckOnSomeOfTheEnumsNames_AndOnNothingElse()
    {
        var columns = await EnumColumnsAsync();
        var checks = await ChecksAsync();

        Assert.All(EnumColumnsHeldNarrower.Reasons, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Value), $"{entry.Key} is listed without a reason.");
            var names = Assert.Single(columns, column => column.Column == entry.Key).Names;
            Assert.True(checks.Any(check => check.Column == entry.Key && Allowed(check.Definition) is { Count: > 0 } allowed && allowed.IsProperSubsetOf(names)),
                $"{entry.Key} is listed as narrower than its enum, but no check on it allows only some of the enum's names.");
        });
    }

    [Theory]
    [InlineData("CHECK (((status)::text = ANY ((ARRAY['Red'::character varying, 'Green'::character varying])::text[])))", true)]
    [InlineData("CHECK ((status = ANY (ARRAY['Green'::text, 'Red'::text])))", true)]
    [InlineData("CHECK (((status IS NULL) OR (status = ANY (ARRAY['Red'::text, 'Green'::text]))))", true)]
    [InlineData("CHECK ((status = ANY (ARRAY['Red'::text])))", false)]
    [InlineData("CHECK ((status = ANY (ARRAY['Red'::text, 'Green'::text, 'Blue'::text])))", false)]
    [InlineData("CHECK ((status <> ALL (ARRAY['Red'::text, 'Green'::text])))", false)]
    [InlineData("CHECK ((status <> ''::text))", false)]
    public void ACheck_CountsOnlyWhenItAllowsExactlyTheNames(string check, bool counts)
    {
        var failures = Failures([("public.lights.status", ["Red", "Green"])], [("public.lights.status", check)]);

        Assert.Equal(counts, failures.Count == 0);
        Assert.Single(Failures([("public.lights.status", ["Red", "Green"])], [("public.lights.other", check)]));
    }

    private static List<string> Failures(IEnumerable<(string Column, string[] Names)> columns, IReadOnlyList<(string Column, string Definition)> checks) =>
        columns
            .Where(column => !checks.Any(check => check.Column == column.Column && Allowed(check.Definition).SetEquals(column.Names)))
            .Select(column => $"  {column.Column}: CHECK ({column.Column.Split('.')[^1]} IN ({string.Join(", ", column.Names.Select(name => $"'{name}'"))}))")
            .Order(StringComparer.Ordinal)
            .ToList();

    private static HashSet<string> Allowed(string definition) =>
        definition.Contains("<>", StringComparison.Ordinal)
            ? []
            : Regex.Matches(definition, "'((?:[^']|'')*)'").Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    private async Task<IReadOnlyList<(string Column, string[] Names)>> EnumColumnsAsync()
    {
        var contextTypes = new List<Type>();
        await using var factory = _fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            contextTypes.AddRange(services
                .Select(descriptor => descriptor.ServiceType)
                .Where(type => type.IsClass && typeof(DbContext).IsAssignableFrom(type))
                .Distinct())));
        await using var scope = factory.Services.CreateAsyncScope();

        return contextTypes
            .Select(type => ((DbContext)scope.ServiceProvider.GetRequiredService(type)).Model)
            .SelectMany(model => model.GetEntityTypes())
            .Where(entity => entity.GetTableName() is not null && !entity.IsMappedToJson())
            .SelectMany(EnumColumns)
            .DistinctBy(column => column.Column)
            .ToList();
    }

    private static IEnumerable<(string Column, string[] Names)> EnumColumns(IEntityType entity)
    {
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        foreach (var property in entity.GetProperties())
        {
            var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            var converter = property.GetTypeMapping().Converter;
            if (type.IsEnum && converter?.ProviderClrType == typeof(string) && property.GetColumnName(table) is { } column)
                yield return ($"{entity.GetSchema() ?? "public"}.{table.Name}.{column}", Enum.GetValues(type).Cast<object>().Select(value => (string)converter.ConvertToProvider(value)!).Distinct().ToArray());
        }
    }

    private async Task<IReadOnlyList<(string Column, string Definition)>> ChecksAsync()
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand(ChecksSql);
        await using var reader = await command.ExecuteReaderAsync();
        var checks = new List<(string, string)>();
        while (await reader.ReadAsync())
            checks.Add((reader.GetString(0), reader.GetString(1)));
        return checks;
    }
}
