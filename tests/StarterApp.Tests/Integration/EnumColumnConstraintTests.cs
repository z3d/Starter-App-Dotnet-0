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
            Assert.True(checks.Any(check => check.Column == entry.Key && Allowed(check) is { Count: > 0 } allowed && allowed.IsProperSubsetOf(names)),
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
    [InlineData("CHECK ((NOT (status = ANY (ARRAY['Red'::text, 'Green'::text]))))", false)]
    [InlineData("CHECK (((status = ANY (ARRAY['Red'::text, 'Green'::text])) OR (length(status) < 3)))", false)]
    [InlineData("CHECK (((status = ANY (ARRAY['Red'::text, 'Green'::text])) OR (status ~ 'Red'::text)))", false)]
    [InlineData("CHECK ((lower(status) = ANY (ARRAY['Red'::text, 'Green'::text])))", false)]
    [InlineData("CHECK (((other IS NULL) OR (status = ANY (ARRAY['Red'::text, 'Green'::text]))))", false)]
    public void ACheck_CountsOnlyWhenItAllowsExactlyTheNames(string check, bool counts)
    {
        var failures = Failures([("public.lights.status", ["Red", "Green"])], [("public.lights.status", check)]);

        Assert.Equal(counts, failures.Count == 0);
        Assert.Single(Failures([("public.lights.status", ["Red", "Green"])], [("public.lights.other", check)]));
    }

    [Fact]
    public void AnEnumWithOneName_IsHeldByACheckThatEqualsIt()
    {
        Assert.Empty(Failures([("public.lights.status", ["Red"])], [("public.lights.status", "CHECK (((status)::text = 'Red'::text))")]));
        Assert.Single(Failures([("public.lights.status", ["Red"])], [("public.lights.status", "CHECK (((status)::text <> 'Red'::text))")]));
    }

    [Fact]
    public void EveryWayAContextMapsAnEnumToText_IsFound()
    {
        using var lamps = new LampContext();
        using var signs = new SignContext();

        var found = EnumColumns([lamps.Model, signs.Model]).Select(column => $"{column.Column}: {string.Join(' ', column.Names)}").Order(StringComparer.Ordinal);

        Assert.Equal(
        [
            "public.lamp_details.glow: Red Green",
            "public.lamps.base_glow: Red Green",
            "public.lamps.colour: On Off",
            "public.lamps.colour: Red Green",
            "public.lamps.spare_glow: Red Green",
        ], found);
    }

    [Fact]
    public async Task AnExpandScriptsNamesCheck_IsOnAColumnThatHoldsAnEnum()
    {
        var enums = (await EnumColumnsAsync()).Select(column => column.Column).ToHashSet(StringComparer.Ordinal);
        var still = await TextColumnsAsync();

        var strays = MigrationCompatibilityConventionTests.NamesChecksOnExistingTables().Where(check => still.Contains(check.Column) && !enums.Contains(check.Column)).ToList();

        Assert.True(strays.Count == 0,
            "The previous build survives a check on a list of names only where it can write nothing else, which is a column that holds an enum; any other takes a Contract script:\n" + string.Join("\n", strays.Select(stray => $"  {stray.Script}: {stray.Column}")));
    }

    private static List<string> Failures(IEnumerable<(string Column, string[] Names)> columns, IReadOnlyList<(string Column, string Definition)> checks) =>
        columns
            .Where(column => !checks.Any(check => check.Column == column.Column && Allowed(check).SetEquals(column.Names)))
            .Select(column => $"  {column.Column}: CHECK ({column.Column.Split('.')[^1]} IN ({string.Join(", ", column.Names.Select(name => $"'{name}'"))}))")
            .Order(StringComparer.Ordinal)
            .ToList();

    // Only the whole of a check that is a list of names, with or without IS NULL, counts: a list joined to anything else by OR, or negated, holds nothing.
    private static HashSet<string> Allowed((string Column, string Definition) check)
    {
        const string literal = "'(?<value>(?:[^']|'')*)'";
        var column = $"\"?{Regex.Escape(check.Column.Split('.')[^1])}\"?";
        var bare = Regex.Replace(check.Definition, @"(?<literal>'(?:[^']|'')*')|::(?:text|character varying)(?:\[\])?|[()]", match => match.Groups["literal"].Success ? match.Value : " ");
        var names = Regex.Match(bare, $@"^CHECK\s+(?:{column}\s+IS\s+NULL\s+OR\s+)?{column}\s+=\s+(?:ANY\s+ARRAY\[\s*{literal}(?:\s*,\s*{literal})*\s*\]|{literal})\s*$");
        return names.Groups["value"].Captures.Select(capture => capture.Value.Replace("''", "'", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
    }

    private async Task<IReadOnlyList<(string Column, string[] Names)>> EnumColumnsAsync()
    {
        var contextTypes = new List<Type>();
        await using var factory = _fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            contextTypes.AddRange(services
                .Select(descriptor => descriptor.ServiceType)
                .Where(type => type.IsClass && typeof(DbContext).IsAssignableFrom(type))
                .Distinct())));
        await using var scope = factory.Services.CreateAsyncScope();

        return EnumColumns(contextTypes.Select(type => ((DbContext)scope.ServiceProvider.GetRequiredService(type)).Model));
    }

    // Read from the tables, not the entities, so a column of a complex type, a second table or a second context is there too, once for each enum mapped to it.
    private static List<(string Column, string[] Names)> EnumColumns(IEnumerable<Microsoft.EntityFrameworkCore.Metadata.IModel> models) =>
        models
            .SelectMany(model => model.GetRelationalModel().Tables)
            .SelectMany(table => table.Columns.SelectMany(column => column.PropertyMappings.Select(mapping => (Column: $"{table.Schema ?? "public"}.{table.Name}.{column.Name}", Names: EnumNames(mapping.Property)))))
            .Where(column => column.Names.Length > 0)
            .DistinctBy(column => (column.Column, string.Join(',', column.Names)))
            .ToList();

    private static string[] EnumNames(Microsoft.EntityFrameworkCore.Metadata.IProperty property)
    {
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        return type.IsEnum && property.GetTypeMapping().Converter is { } converter && converter.ProviderClrType == typeof(string)
            ? Enum.GetValues(type).Cast<object>().Select(value => (string)converter.ConvertToProvider(value)!).Distinct().ToArray()
            : [];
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

    private async Task<HashSet<string>> TextColumnsAsync()
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand("SELECT table_schema || '.' || table_name || '.' || column_name FROM information_schema.columns WHERE data_type IN ('text', 'character varying')");
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));
        return columns;
    }

    private enum Colour { Red, Green }

    private enum Power { On, Off }

    private sealed class Lamp
    {
        public int Id { get; set; }

        public Colour Colour { get; set; }

        public Colour Rated { get; set; }

        public Colour? DetailGlow { get; set; }

        public Fitting Base { get; set; } = new();

        public Fitting Spare { get; set; } = new();
    }

    private sealed class Fitting
    {
        public Colour Glow { get; set; }
    }

    private sealed class Sign
    {
        public int Id { get; set; }

        public Power Colour { get; set; }
    }

    // An enum as a property, in an owned type, in a complex type and in a second table; Rated is kept as a number, so it is not text.
    private sealed class LampContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql("Host=model-only");

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Lamp>(lamp =>
        {
            lamp.ToTable("lamps").SplitToTable("lamp_details", details => details.Property(l => l.DetailGlow).HasColumnName("glow"));
            lamp.Property(l => l.Colour).HasColumnName("colour").HasConversion<string>();
            lamp.Property(l => l.DetailGlow).HasConversion<string>();
            lamp.OwnsOne(l => l.Base, fitting => fitting.Property(f => f.Glow).HasColumnName("base_glow").HasConversion<string>());
            lamp.ComplexProperty(l => l.Spare, fitting => fitting.Property(f => f.Glow).HasColumnName("spare_glow").HasConversion<string>());
        });
    }

    // A second context on the same table, which reads the same column as another enum.
    private sealed class SignContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql("Host=model-only");

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Sign>().ToTable("lamps").Property(sign => sign.Colour).HasColumnName("colour").HasConversion<string>();
    }
}
