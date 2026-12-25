namespace StarterApp.Tests.Conventions;

public partial class LimitConventionTests : ConventionTestBase
{
    [Fact]
    public void EveryLimitOnTimeOrMoney_HasAPropertyOverItsRangeOrAReason()
    {
        var types = DomainTypes().Concat(SharedKernelAssembly.GetTypes()).Where(type => !type.Name.Contains('<', StringComparison.Ordinal));
        var problems = Problems(types, FuzzSource(), LimitsNotFuzzed.Reasons);

        Assert.True(problems.Count == 0,
            "A domain limit on time or money is named in a property under Fuzzing/ that runs over the whole range, the ordinary side of the limit included: a rule can be right " +
            "at its edges and wrong for the values it meets every day (a time of day less a later one reads as most of a day). " +
            "One with no property yet is listed in LimitsNotFuzzed with the reason:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void TheCheck_FindsLimitsByTypeAndByUnit_AndReadsTheList()
    {
        Type[] types = [typeof(SyntheticLimits.Booking)];
        const string named = "Booking.GraceMinutes Booking.Surcharge Booking.Window Booking.Closes Booking.NoticeDays";
        var none = new Dictionary<string, string>();

        Assert.Empty(Problems(types, named, none));
        Assert.Equal(
        [
            "Booking.Closes: no property under Fuzzing/ names it",
            "Booking.GraceMinutes: no property under Fuzzing/ names it",
            "Booking.NoticeDays: no property under Fuzzing/ names it",
            "Booking.Surcharge: no property under Fuzzing/ names it",
            "Booking.Window: no property under Fuzzing/ names it",
        ], Problems(types, "OtherBooking.GraceMinutes Booking.GraceMinutesOld", none));
        Assert.Equal(["Booking.Window: listed without a reason"], Problems(types, named.Replace("Booking.Window ", "", StringComparison.Ordinal), new Dictionary<string, string> { ["Booking.Window"] = "" }));
        Assert.Equal(["Booking.Window: listed, but a property names it or it is gone; remove the entry"], Problems(types, named, new Dictionary<string, string> { ["Booking.Window"] = "Open: a tracker entry" }));
    }

    private static List<string> Problems(IEnumerable<Type> types, string fuzzSource, IReadOnlyDictionary<string, string> listed)
    {
        var bare = types.SelectMany(Limits).Distinct(StringComparer.Ordinal)
            .Where(limit => !Regex.IsMatch(fuzzSource, $@"(?<!\w){Regex.Escape(limit)}(?!\w)")).ToHashSet(StringComparer.Ordinal);

        return bare.Where(limit => !listed.ContainsKey(limit)).Select(limit => $"{limit}: no property under Fuzzing/ names it")
            .Concat(listed.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => $"{entry.Key}: listed without a reason"))
            .Concat(listed.Keys.Where(limit => !bare.Contains(limit)).Select(limit => $"{limit}: listed, but a property names it or it is gone; remove the entry"))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    // A constant or a static readonly field that is a span, a time of day or an amount, or a whole number named by its unit. A text length or a count is a boundary test's work.
    private static IEnumerable<string> Limits(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(field => (field.IsLiteral || field.IsInitOnly) && !field.Name.Contains('<', StringComparison.Ordinal))
            .Where(field => field.FieldType == typeof(TimeSpan) || field.FieldType == typeof(TimeOnly) || field.FieldType == typeof(decimal)
                            || ((field.FieldType == typeof(int) || field.FieldType == typeof(long) || field.FieldType == typeof(double)) && Unit().IsMatch(field.Name)))
            .Select(field => $"{type.Name}.{field.Name}");

    private static string FuzzSource() =>
        string.Join('\n', Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, "tests", typeof(LimitConventionTests).Assembly.GetName().Name!, "Fuzzing"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText));

    [GeneratedRegex("(Seconds|Minutes|Hours|Days|Weeks|Months|Years|Cents|Percent|BasisPoints)")]
    private static partial Regex Unit();
}
