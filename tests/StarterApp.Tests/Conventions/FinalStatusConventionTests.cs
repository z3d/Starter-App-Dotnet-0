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
