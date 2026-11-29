namespace StarterApp.Tests.Conventions;

// Shadows Conventional's MustConformTo (nearer namespace wins), so a filter that matches nothing fails instead of passing.
internal static class NonEmptyConformance
{
    public static WrappedConventionResult MustConformTo(this IEnumerable<Type> types, IConventionSpecification conventionSpecification)
    {
        var found = types.ToList();
        Assert.True(found.Count > 0,
            $"The types checked against '{conventionSpecification.GetType().Name}' are empty: the test's filter matches nothing, so it would pass while checking nothing.");
        return Conformist.MustConformTo(found, conventionSpecification);
    }
}
