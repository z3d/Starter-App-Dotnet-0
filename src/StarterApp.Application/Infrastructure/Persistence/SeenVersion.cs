namespace StarterApp.Application.Infrastructure.Persistence;

// A form saves what is in its boxes over whatever is there. So it says which version of the record it was filled in from, and one that has been overtaken
// saves nothing: the later of two people would otherwise put back what the first had put right, and neither would know.
public static class SeenVersion
{
    public static string Of(uint rowVersion) => rowVersion.ToString(CultureInfo.InvariantCulture);

    public static string Of(int corrections) => corrections.ToString(CultureInfo.InvariantCulture);

    // Whether it is a version at all, and not something typed.
    public static IEnumerable<ValidationError> Errors(string? seen)
    {
        if (seen is not null && !uint.TryParse(seen, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            yield return new ValidationError(nameof(SeenVersion), "SeenVersion is the version that came with the record.");
    }

    // A request that names no version is taken only while there has been but one.
    public static void Ensure(string? seen, string now, bool changedSinceItWasMade, string what)
    {
        if (seen is null ? changedSinceItWasMade : !string.Equals(seen, now, StringComparison.Ordinal))
            throw new DomainRuleException($"{what} changed since you opened this, and nothing was saved. Open it again to see it as it is now.");
    }
}
