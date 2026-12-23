namespace StarterApp.Tests.Conventions;

public class FinalStatusConventionTests : ConventionTestBase
{
    [Fact]
    public void NoFinalStatus_AllowsATransition()
    {
        var violations = CoreProductionAssemblies.SelectMany(Violations).ToList();

        Assert.True(violations.Count == 0,
            "A status the aggregate calls final (IsFinal) must allow no transition, itself included. Give the case a new forward status " +
            "or a named method that starts a new record; never an edge out of a final status:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void TheSweep_FindsEveryEdgeOutOfAFinalStatus_InATableOrAPredicate()
    {
        var violations = Violations(typeof(FinalStatusConventionTests).Assembly).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(
        [
            $"{typeof(SyntheticFinalStatus.ClaimWithPaidBackEdge).FullName}: Paid is final but Paid -> Approved is allowed",
            $"{typeof(SyntheticFinalStatus.TicketThatReopens).FullName}: Closed is final but Closed -> Closed is allowed",
            $"{typeof(SyntheticFinalStatus.TicketThatReopens).FullName}: Closed is final but Closed -> Open is allowed",
        ], violations);
    }

    [Fact]
    public void EveryStatusThatChanges_IsSweptOrListedWithAReason()
    {
        var problems = AdoptionProblems(DomainEntityTypes(), StatusesNotSwept.Reasons);

        Assert.True(problems.Count == 0,
            "A domain class whose status changes implements IStatusTransitions for it, so the sweep above sees its final statuses; without that the sweep " +
            "passes having looked at nothing. One that cannot yet is listed in StatusesNotSwept with the reason:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void TheAdoptionCheck_NamesAnUnguardedStatus_ABlankReasonAndAStaleEntry()
    {
        var key = $"{typeof(SyntheticFinalStatus.RefundNobodyGuards).FullName}.Status";
        Type[] types = [typeof(SyntheticFinalStatus.RefundNobodyGuards), typeof(SyntheticFinalStatus.GuardedRefund), typeof(SyntheticFinalStatus.RefundReport)];

        Assert.Equal([$"{key}: ClaimStatus is not swept"], AdoptionProblems(types, new Dictionary<string, string>()));
        Assert.Empty(AdoptionProblems(types, new Dictionary<string, string> { [key] = "Open: a tracker entry" }));
        Assert.Equal([$"{key}: listed without a reason"], AdoptionProblems(types, new Dictionary<string, string> { [key] = " " }));
        Assert.Contains("Gone.Status: listed, but no unguarded status has that name; remove the entry",
            AdoptionProblems(types, new Dictionary<string, string> { ["Gone.Status"] = "Open: a tracker entry" }));
    }

    // A status is an enum named ...Status or ...State; one that is only read, or set only at construction, cannot be moved back.
    private static List<string> AdoptionProblems(IEnumerable<Type> types, IReadOnlyDictionary<string, string> listed)
    {
        var unguarded = types.SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(property => (Type: type, Property: property, Status: Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType)))
            .Where(status => status.Status.IsEnum && (status.Status.Name.EndsWith("Status", StringComparison.Ordinal) || status.Status.Name.EndsWith("State", StringComparison.Ordinal)))
            .Where(status => Changes(status.Property) && !typeof(IStatusTransitions<>).MakeGenericType(status.Status).IsAssignableFrom(status.Type))
            .ToDictionary(status => $"{status.Type.FullName}.{status.Property.Name}", status => status.Status.Name);

        return unguarded.Where(status => !listed.ContainsKey(status.Key)).Select(status => $"{status.Key}: {status.Value} is not swept")
            .Concat(listed.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => $"{entry.Key}: listed without a reason"))
            .Concat(listed.Keys.Where(key => !unguarded.ContainsKey(key)).Select(key => $"{key}: listed, but no unguarded status has that name; remove the entry"))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static bool Changes(PropertyInfo property) =>
        property.SetMethod is { } setter && !setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));

    internal static IEnumerable<string> Violations(Assembly assembly)
    {
        var sweep = typeof(FinalStatusConventionTests).GetMethod(nameof(Sweep), BindingFlags.NonPublic | BindingFlags.Static)!;

        foreach (var type in assembly.GetTypes().Where(t => !t.IsInterface && !t.IsAbstract))
            foreach (var rule in type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IStatusTransitions<>)))
                foreach (var violation in (IEnumerable<string>)sweep.MakeGenericMethod(type, rule.GetGenericArguments()[0]).Invoke(null, null)!)
                    yield return violation;
    }

    private static IEnumerable<string> Sweep<TAggregate, TStatus>()
        where TAggregate : IStatusTransitions<TStatus>
        where TStatus : struct, Enum
    {
        foreach (var from in Enum.GetValues<TStatus>().Where(TAggregate.IsFinal))
            foreach (var to in Enum.GetValues<TStatus>())
                if (TAggregate.CanTransition(from, to))
                    yield return $"{typeof(TAggregate).FullName}: {from} is final but {from} -> {to} is allowed";
    }
}
