namespace StarterApp.Tests.Conventions;

// One SaveChanges per handler and reads through Dapper are the rule; each way around it is listed here with its reason.
public class RawDataAccessConventionTests : ConventionTestBase
{
    private static readonly HashSet<string> RawCalls = new(StringComparer.Ordinal)
    {
        "BeginTransaction", "BeginTransactionAsync",
        "ExecuteUpdate", "ExecuteUpdateAsync", "ExecuteDelete", "ExecuteDeleteAsync",
        "FromSql", "FromSqlRaw", "FromSqlInterpolated", "SqlQuery", "SqlQueryRaw",
        "ExecuteSql", "ExecuteSqlRaw", "ExecuteSqlRawAsync", "ExecuteSqlInterpolated", "ExecuteSqlInterpolatedAsync", "ExecuteSqlAsync",
    };

    private static readonly Dictionary<(string Type, string Call), string> Allowed = new()
    {
        [("CreateOrderCommandHandler", "BeginTransactionAsync")] = "Stock reservation and the order commit together inside the execution strategy (docs/DECISIONS.md, the anti-oversell guard).",
        [("CreateOrderCommandHandler", "ExecuteUpdateAsync")] = "UPDATE products SET stock = stock - qty WHERE stock >= qty is the anti-oversell guard; a tracked load would turn contention into retries.",
        [("OutboxProcessor", "BeginTransactionAsync")] = "The claim holds its row locks until the batch is marked (docs/DECISIONS.md, Outbox and eventing).",
        [("OutboxProcessor", "FromSqlRaw")] = "FOR UPDATE SKIP LOCKED has no LINQ form; it lets replicas claim disjoint batches.",
        [("OutboxProcessor", "ExecuteDeleteAsync")] = "The retention purge deletes processed rows in bulk without loading them.",
    };

    [Fact]
    public void RawDataAccess_InTheApplication_IsListedWithItsReason()
    {
        var found = ApplicationTypes()
            .Where(type => !IsCompilerGenerated(type))
            .SelectMany(type => MethodsWithEveryNestedType(type).SelectMany(RawCallsIn).Select(call => (Type: type.Name, Call: call)))
            .Distinct()
            .ToList();

        var unlisted = found.Where(entry => !Allowed.ContainsKey(entry)).Select(entry => $"{entry.Type} calls {entry.Call}");
        var stale = Allowed.Keys.Where(entry => !found.Contains(entry)).Select(entry => $"{entry.Type} no longer calls {entry.Call}; remove it from Allowed");
        var failures = unlisted.Concat(stale).ToList();

        Assert.True(failures.Count == 0,
            "A handler saves once through the change tracker and reads through Dapper; a transaction, bulk update or raw SQL needs an entry with its reason in Allowed:\n" +
            string.Join("\n", failures));
    }

    // Lambdas inside async methods nest two deep (a display class holding a state machine), deeper than GetAllMethodsIncludingStateMachines looks.
    private static IEnumerable<MethodInfo> MethodsWithEveryNestedType(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetMethods(flags)
            .Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(MethodsWithEveryNestedType));
    }

    private static IEnumerable<string> RawCallsIn(MethodInfo method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
            return [];

        var calls = new List<string>();
        IlInstructionWalker.Walk(il, (opcode, _, operandStart, operandSize) =>
        {
            if (opcode is not (0x28 or 0x6F) || operandSize < 4 || operandStart + 3 >= il.Length)
                return;

            try
            {
                var member = method.Module.ResolveMember(BitConverter.ToInt32(il, operandStart),
                    method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null,
                    method.IsGenericMethod ? method.GetGenericArguments() : null);
                if (member is not null && RawCalls.Contains(member.Name) && member.DeclaringType?.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true)
                    calls.Add(member.Name);
            }
            catch (ArgumentException)
            {
            }
        });

        return calls;
    }
}
