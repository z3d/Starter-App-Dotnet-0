namespace StarterApp.Tests.Conventions;

public partial class CqrsConventionTests : ConventionTestBase
{
    // === Data Access Separation ===

    [Fact]
    public void CommandHandlers_MustNotDependOnIDbConnection()
    {
        var commandHandlers = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.Name.EndsWith("CommandHandler") &&
                   !IsCompilerGenerated(t));
        commandHandlers
            .MustConformTo(Convention.MustNotTakeADependencyOn(typeof(System.Data.IDbConnection), "Commands should use ApplicationDbContext for writes"))
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void QueryHandlers_MustNotDependOnDbContext()
    {
        var queryHandlers = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.Name.EndsWith("QueryHandler") &&
                   !IsCompilerGenerated(t));
        queryHandlers
            .MustConformTo(Convention.MustNotTakeADependencyOn(typeof(ApplicationDbContext), "Queries should use IDbConnection/Dapper for reads"))
            .WithFailureAssertion(Assert.Fail);
    }

    // The tests above forbid a command handler from taking IDbConnection, but a handler that
    // takes neither dependency would pass them and still write outside EF. Every command
    // handler must take ApplicationDbContext or its module's DbContext.
    [Fact]
    public void CommandHandlers_MustDependOnApplicationDbContext()
    {
        var commandHandlers = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.Name.EndsWith("CommandHandler", StringComparison.Ordinal) &&
                   !IsCompilerGenerated(t))
            .ToList();

        // Guard against a vacuous pass: if the discovery filter ever stops matching handlers
        // (renamed suffix, moved assembly) the violation check below would silently pass.
        Assert.NotEmpty(commandHandlers);

        var violations = commandHandlers
            .Where(t => !t.GetConstructors()
                .Any(ctor => ctor.GetParameters().Any(p => typeof(DbContext).IsAssignableFrom(p.ParameterType))))
            .Select(t => t.FullName ?? t.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.True(violations.Count == 0,
            "Command handlers must inject ApplicationDbContext or their module's DbContext — writes flow through EF Core, not Dapper " +
            "(CQRS: Commands → EF Core → DTOs). A handler injecting neither data-access type would otherwise " +
            "pass CommandHandlers_MustNotDependOnIDbConnection while silently bypassing the write path:\n" +
            string.Join("\n", violations));
    }

    [Fact]
    public void ResourceQueries_MustBeOwnerScoped()
    {
        var queryTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>)))
            .Where(t => !typeof(IOwnerScopedRequest).IsAssignableFrom(t))
            .Select(t => t.FullName ?? t.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.True(queryTypes.Count == 0,
            "Resource queries must implement IOwnerScopedRequest so reads cannot drift back to global visibility:\n" +
            string.Join("\n", queryTypes));
    }

    // Provably-gated sub-queries that intentionally omit owner predicates because a prior owner-scoped
    // fetch in the SAME handler gates them: an unauthorized caller gets null/empty from the gating query
    // and never reaches the sub-query. This is the ONLY sanctioned escape from per-literal owner filtering.
    // Keep it tiny, match a distinctive SQL fragment, and document why each entry is safe — a new entry is
    // a deliberate security decision, not a way to silence the test.
    private static readonly (string HandlerFullName, string SqlFragment, string Reason)[] GatedSubQueryExemptions =
    [
        (
            "StarterApp.Application.Queries.GetOrderByIdQueryHandler",
            "WHERE order_id = @Id",
            "items fetch runs only after the owner-scoped order fetch (orderSql) returns non-null; a " +
            "cross-owner caller gets null before this executes, so keying by order_id alone cannot leak rows."),
    ];

    // Selected by a rule read from the migrations (every table with an owner_subject column) and over every query handler, so a derived project's own owned tables are held to it once the sample is gone. A tenant's rows are kept apart by row-level security (TenantRowSecurityTests), not by this.
    [Fact]
    public void QueryHandlers_FilterEveryOwnedTableByTheCallersSubject()
    {
        var scripts = Directory.GetFiles(Path.Combine(TestPaths.RepoRoot, "src", "StarterApp.DbMigrator", "Scripts"), "*.sql").Select(File.ReadAllText).ToList();

        var failures = OwnerScopeFailures(
            ApplicationTypes().Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("QueryHandler", StringComparison.Ordinal)),
            MigrationColumns.TablesWithColumn(scripts, "owner_subject"));

        Assert.True(failures.Count == 0,
            "Every SELECT over a table with an owner_subject filters owner_subject = @OwnerSubject, in each SELECT of the string:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void TheOwnerRule_FindsTheOwnedTablesFromTheMigrations_AndAnUnscopedSelectOverThem()
    {
        string[] scripts =
        [
            "CREATE TABLE billing.invoices (id int NOT NULL, tenant_id varchar(100) NOT NULL, owner_subject varchar(200) NOT NULL);",
            "CREATE TABLE billing.notes (id int NOT NULL);\nALTER TABLE billing.notes ADD COLUMN owner_subject varchar(200) NULL;",
            "CREATE TABLE billing.currencies (code char(3) NOT NULL);",
        ];
        var ownedTables = MigrationColumns.TablesWithColumn(scripts, "owner_subject");

        Assert.Equal(["invoices", "notes"], ownedTables.Order(StringComparer.Ordinal));
        Assert.Equal(["invoices"], MigrationColumns.TablesWithColumn(scripts, "tenant_id"));
        Assert.Single(OwnerScopeFailures([typeof(SyntheticUnscopedQueryHandler)], ownedTables));
    }

    private sealed class SyntheticUnscopedQueryHandler
    {
        public static string Sql() => "SELECT id FROM billing.invoices WHERE tenant_id = @TenantId; SELECT code FROM billing.currencies";
    }

    private static List<string> OwnerScopeFailures(IEnumerable<Type> handlers, IReadOnlyCollection<string> ownedTables)
    {
        var failures = new List<string>();
        if (ownedTables.Count == 0)
            return failures;

        var tables = TableRegex(ownedTables);
        foreach (var handler in handlers)
        {
            foreach (var literal in ExtractStringLiterals(handler).Where(literal => literal.Contains("SELECT", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var select in SqlSelectBlocks.Unscoped(literal, tables, sql => OwnerSubjectPredicateRegex().IsMatch(sql)))
                {
                    var exempt = GatedSubQueryExemptions.Any(e =>
                        string.Equals(handler.FullName, e.HandlerFullName, StringComparison.Ordinal) &&
                        select.Contains(e.SqlFragment, StringComparison.Ordinal));
                    if (!exempt)
                        failures.Add($"{handler.FullName} has a SELECT without owner_subject = @OwnerSubject that is not a documented gated-subquery exemption: {select}");
                }
            }
        }

        return failures.Distinct().OrderBy(message => message, StringComparer.Ordinal).ToList();
    }

    private static Regex TableRegex(IEnumerable<string> tables) =>
        new($@"\b(?:{string.Join("|", tables.Select(Regex.Escape))})\b", RegexOptions.IgnoreCase);

    [Theory]
    [InlineData("SELECT id FROM orders WHERE owner_subject = @OwnerSubject AND tenant_id = @TenantId", 0)]
    [InlineData("SELECT id FROM orders WHERE owner_subject = @OwnerSubject AND tenant_id = @TenantId; SELECT id FROM customers WHERE owner_subject = @OwnerSubject", 1)]
    [InlineData("SELECT id FROM orders WHERE owner_subject = @OwnerSubject AND tenant_id = @TenantId UNION ALL SELECT id FROM orders WHERE status = 'Paid'", 1)]
    [InlineData("SELECT o.id, (SELECT count(*) FROM orders) AS total FROM orders o WHERE o.owner_subject = @OwnerSubject AND o.tenant_id = @TenantId", 1)]
    [InlineData("WITH paid AS (SELECT id FROM orders WHERE status = 'Paid') SELECT id FROM paid", 1)]
    [InlineData("SELECT id FROM orders -- owner_subject = @OwnerSubject AND tenant_id = @TenantId", 1)]
    [InlineData("WITH mine AS (SELECT id FROM orders WHERE owner_subject = @OwnerSubject AND tenant_id = @TenantId) SELECT id FROM mine", 0)]
    [InlineData("SELECT o.id, t.total FROM orders o LEFT JOIN LATERAL (SELECT SUM(quantity) AS total FROM order_items WHERE order_id = o.id) t ON TRUE WHERE o.owner_subject = @OwnerSubject AND o.tenant_id = @TenantId", 0)]
    [InlineData("SELECT o.id FROM orders o WHERE o.owner_subject = @OwnerSubject AND o.tenant_id = @TenantId AND EXISTS (SELECT 1 FROM order_items i WHERE i.order_id = o.id)", 0)]
    [InlineData("SELECT u.id FROM audit u WHERE EXISTS (SELECT 1 FROM orders o WHERE o.id = u.order_id)", 1)]
    [InlineData("SELECT id FROM orders WHERE note <> ';' AND owner_subject = @OwnerSubject AND tenant_id = @TenantId", 0)]
    [InlineData("SELECT id FROM orders WHERE note <> '--' AND owner_subject = @OwnerSubject AND tenant_id = @TenantId", 0)]
    [InlineData("SELECT id FROM orders WHERE note <> '--' AND status = 'Paid'; SELECT id FROM customers WHERE owner_subject = @OwnerSubject", 2)]
    [InlineData("SELECT id FROM orders -- don't\nWHERE owner_subject = @OwnerSubject AND tenant_id = @TenantId", 0)]
    [InlineData("SELECT o.id FROM orders o WHERE o.owner_subject = @OwnerSubject AND o.tenant_id = @TenantId AND EXISTS (SELECT 1 FROM orders.order_items i WHERE i.quantity > 1)", 1)]
    public void TheTenantPredicateCheck_ReadsEachSelectInAString(string sql, int expectedUnscoped)
    {
        var unscoped = SqlSelectBlocks.Unscoped(sql, OwnedTableRegex(), IsOwnerScoped);

        Assert.True(unscoped.Count == expectedUnscoped,
            $"expected {expectedUnscoped} unscoped SELECT(s), found {unscoped.Count}:\n" + string.Join("\n", unscoped));
    }

    private static bool IsOwnerScoped(string sql) =>
        OwnerSubjectPredicateRegex().IsMatch(sql) && TenantPredicateRegex().IsMatch(sql);

    [Fact]
    public void QueryHandlers_MustInjectOwnerOnlyPolicy()
    {
        var violations = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("QueryHandler", StringComparison.Ordinal))
            .Where(t => !t.GetConstructors().Any(ctor => ctor.GetParameters().Any(parameter => parameter.ParameterType == typeof(IOwnerOnlyPolicy))))
            .Select(t => t.FullName ?? t.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.True(violations.Count == 0,
            "Query handlers must inject IOwnerOnlyPolicy so reads are filtered by the current owner scope:\n" +
            string.Join("\n", violations));
    }

    [Fact]
    public void CommandHandlers_MustInjectOwnerOnlyPolicy()
    {
        var violations = ApplicationAssembly
            .GetAllTypesImplementingOpenGenericType(typeof(IRequestHandler<,>))
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("CommandHandler", StringComparison.Ordinal))
            .Where(t => !t.GetConstructors().Any(ctor => ctor.GetParameters().Any(parameter => parameter.ParameterType == typeof(IOwnerOnlyPolicy))))
            .Select(t => t.FullName ?? t.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.True(violations.Count == 0,
            "Command handlers must inject IOwnerOnlyPolicy so mutations are owner-authorized consistently:\n" +
            string.Join("\n", violations));
    }

    [Fact]
    public void NonCreateCommands_MustBeOwnerAuthorizedMutations()
    {
        // The exemption is an explicit list, not a name prefix. CreateOrderCommand starts with
        // "Create" but touches an existing customer and existing product stock, so it is not here.
        var violations = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(ICommand).IsAssignableFrom(t))
            .Where(t => t.Name.EndsWith("Command", StringComparison.Ordinal))
            .Where(t => !CommandsThatOnlyCreateANewAggregate.Contains(t))
            .Where(t => !CommandsOnTheCallersOwnTenantRow.Contains(t))
            .Where(t => !typeof(IOwnerAuthorizedMutation).IsAssignableFrom(t))
            .Select(t => t.FullName ?? t.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.True(violations.Count == 0,
            "Commands that touch an existing owner-scoped aggregate must implement IOwnerAuthorizedMutation " +
            "so OwnerAuthorizationWriteGuard can refuse a write the handler did not authorize. Only commands that " +
            "create a new aggregate and touch nothing else may be listed in CommandsThatOnlyCreateANewAggregate:\n" +
            string.Join("\n", violations));
    }

    private static readonly HashSet<Type> CommandsThatOnlyCreateANewAggregate =
    [
        typeof(CreateCustomerCommand),
        typeof(CreateProductCommand),
    ];

    // Keyed by the token's own tenant with no owner subject; who may write it is the endpoint's settings:write scope.
    private static readonly HashSet<Type> CommandsOnTheCallersOwnTenantRow =
    [
        typeof(UpdateTenantSettingsCommand),
    ];

    [Fact]
    public void OwnerAuthorizedMutations_MustBeCommands()
    {
        var violations = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(IOwnerAuthorizedMutation).IsAssignableFrom(t))
            .Where(t => !typeof(ICommand).IsAssignableFrom(t))
            .Select(t => t.FullName ?? t.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.True(violations.Count == 0,
            "IOwnerAuthorizedMutation marks commands only — queries enforce owner scope through SQL filters, " +
            "not through IOwnerOnlyPolicy.Authorize:\n" +
            string.Join("\n", violations));
    }

    // Injecting IOwnerOnlyPolicy is necessary but not sufficient — a handler that injects it and
    // never calls it provides zero owner authorization. These tests scan handler IL (including async
    // state machines) for an actual call to a member declared on IOwnerOnlyPolicy, closing the gap
    // where the injection tests above could pass for an inject-and-forget handler.

    [Fact]
    public void CommandHandlers_MustInvokeOwnerOnlyPolicy()
    {
        var handlers = ApplicationAssembly
            .GetAllTypesImplementingOpenGenericType(typeof(IRequestHandler<,>))
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("CommandHandler", StringComparison.Ordinal))
            .Where(InjectsOwnerOnlyPolicy)
            .ToList();

        AssertInvokesOwnerOnlyPolicy(handlers, "Command");
    }

    [Fact]
    public void QueryHandlers_MustInvokeOwnerOnlyPolicy()
    {
        var handlers = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("QueryHandler", StringComparison.Ordinal))
            .Where(InjectsOwnerOnlyPolicy)
            .ToList();

        AssertInvokesOwnerOnlyPolicy(handlers, "Query");
    }

    private static bool InjectsOwnerOnlyPolicy(Type handler)
    {
        return handler.GetConstructors()
            .Any(ctor => ctor.GetParameters().Any(parameter => parameter.ParameterType == typeof(IOwnerOnlyPolicy)));
    }

    private static void AssertInvokesOwnerOnlyPolicy(IReadOnlyCollection<Type> handlers, string kind)
    {
        Assert.NotEmpty(handlers);

        // A handler for an IOwnerAuthorizedMutation must call Authorize itself; GetRequiredScope
        // alone stamps ownership and checks nothing. Other handlers may call either member.
        var violations = handlers
            .Where(handler => !GetAllMethodsIncludingStateMachines(handler)
                .Any(method => HandlesOwnerAuthorizedMutation(handler)
                    ? IlReferencesMember(method, nameof(IOwnerOnlyPolicy), nameof(IOwnerOnlyPolicy.Authorize))
                    : IlReferencesType(method, nameof(IOwnerOnlyPolicy))))
            .Select(handler => handler.FullName ?? handler.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.True(violations.Count == 0,
            $"{kind} handlers that inject IOwnerOnlyPolicy must actually call it (Authorize/GetRequiredScope) — " +
            "injecting the policy without invoking it provides no owner authorization:\n" +
            string.Join("\n", violations));
    }

    private static bool HandlesOwnerAuthorizedMutation(Type handler)
    {
        return handler.GetInterfaces()
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>))
            .Any(i => typeof(IOwnerAuthorizedMutation).IsAssignableFrom(i.GetGenericArguments()[0]));
    }

    private static IEnumerable<Type> GetOwnerScopedQueryHandlers()
    {
        return ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("QueryHandler", StringComparison.Ordinal))
            .Where(handler => handler.GetInterfaces().Any(i =>
                i.IsGenericType &&
                i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>) &&
                typeof(IOwnerScopedRequest).IsAssignableFrom(i.GetGenericArguments()[0])));
    }

    [GeneratedRegex(@"\b(?:\w+\.)?owner_subject\s*=\s*@OwnerSubject\b", RegexOptions.IgnoreCase)]
    private static partial Regex OwnerSubjectPredicateRegex();

    [GeneratedRegex(@"\b(?:\w+\.)?tenant_id\s*=\s*@TenantId\b", RegexOptions.IgnoreCase)]
    private static partial Regex TenantPredicateRegex();

    [GeneratedRegex(@"\b(?:customers|products|orders|order_items)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OwnedTableRegex();

    // === Handler Wiring ===

    [Fact]
    public void EveryCommand_MustHaveAHandler()
    {
        var allHandlers = ApplicationAssembly
            .GetAllTypesImplementingOpenGenericType(typeof(IRequestHandler<,>))
            .Distinct().ToArray();

        var commandsWithResponse = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.GetInterfaces().Any(i => i == typeof(ICommand)) &&
                   t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>)));

        commandsWithResponse
            .MustConformTo(Convention.RequiresACorrespondingImplementationOf(
                typeof(IRequestHandler<,>), allHandlers))
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void EveryQuery_MustHaveAHandler()
    {
        var allHandlers = ApplicationAssembly
            .GetAllTypesImplementingOpenGenericType(typeof(IRequestHandler<,>))
            .ToArray();

        var queryTypes = ApplicationAssembly
            .GetAllTypesImplementingOpenGenericType(typeof(IQuery<>));

        queryTypes
            .MustConformTo(Convention.RequiresACorrespondingImplementationOf(
                typeof(IRequestHandler<,>), allHandlers))
            .WithFailureAssertion(Assert.Fail);
    }

    // === Validator Coverage ===
    // AI-agent maintained: mechanical rule eliminates judgment calls about which commands "need" validators.
    // Agents generate boilerplate cheaply; ambiguity about coverage is the real risk.

    [Fact]
    public void EveryCommand_MustHaveAValidator()
    {
        var validatorTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && !IsCompilerGenerated(t))
            .ToArray();

        var commandTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.GetInterfaces().Any(i => i == typeof(ICommand)));

        foreach (var command in commandTypes)
        {
            var expectedValidator = typeof(IValidator<>).MakeGenericType(command);
            var hasValidator = validatorTypes.Any(t => expectedValidator.IsAssignableFrom(t));
            Assert.True(hasValidator,
                $"Command {command.Name} must have a validator implementing IValidator<{command.Name}>. " +
                "This codebase is AI-agent maintained — every command requires a validator for structured error responses.");
        }
    }

    [Fact]
    public void EveryQuery_MustHaveAValidator()
    {
        var validatorTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract && !IsCompilerGenerated(t))
            .ToArray();

        var queryTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.GetInterfaces().Any(i =>
                       i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>)));

        foreach (var query in queryTypes)
        {
            var expectedValidator = typeof(IValidator<>).MakeGenericType(query);
            var hasValidator = validatorTypes.Any(t => expectedValidator.IsAssignableFrom(t));
            Assert.True(hasValidator,
                $"Query {query.Name} must have a validator implementing IValidator<{query.Name}>. " +
                "This codebase is AI-agent maintained — every query requires a validator for structured error responses.");
        }
    }

    // === Dual Interface Enforcement ===

    [Fact]
    public void Commands_MustImplementBothICommandAndIRequest()
    {
        var commandTypes = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.GetInterfaces().Any(i => i == typeof(ICommand)));
        commandTypes
            .MustConformTo(new MustImplementRequestInterfaceConvention())
            .WithFailureAssertion(Assert.Fail);

        var requestsInCommandNs = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.Namespace != null && t.Namespace.Contains("Commands") &&
                   !t.Name.EndsWith("Handler") && !IsCompilerGenerated(t) &&
                   t.GetInterfaces().Any(i =>
                       i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>)));
        requestsInCommandNs
            .MustConformTo(new MustImplementMarkerInterfaceConvention(typeof(ICommand)))
            .WithFailureAssertion(Assert.Fail);
    }

    [Fact]
    public void RequestsInQueryNamespace_MustImplementIQuery()
    {
        // The other direction (every IQuery is dispatchable) is a compiler guarantee now:
        // IQuery<TResult> : IRequest<TResult>. Only the cohort-escape half needs a test.
        var requestsInQueryNs = ApplicationTypes()
            .Where(t => t.IsClass && !t.IsAbstract &&
                   t.Namespace != null && t.Namespace.Contains("Queries") &&
                   !t.Name.EndsWith("Handler") && !IsCompilerGenerated(t) &&
                   t.GetInterfaces().Any(i =>
                       i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>)));
        requestsInQueryNs
            .MustConformTo(new MustImplementGenericMarkerInterfaceConvention(typeof(IQuery<>)))
            .WithFailureAssertion(Assert.Fail);
    }

    // The assistant's queries read no table: they answer from the route catalogue and the model, so they return DTOs.
    private static readonly Dictionary<string, string> QueriesReturningDtos = new(StringComparer.Ordinal)
    {
        ["GetAssistantRoutesQuery"] = "Built from the endpoint catalogue, not read from the database.",
        ["GetAssistantStatusQuery"] = "Reports configuration, not rows.",
        ["NextAssistantTurnQuery"] = "The model's reply, not rows.",
    };

    [Fact]
    public void Queries_ReturnReadModels_AndCommands_ReturnDtos()
    {
        var failures = ResultTypeFailures(ApplicationTypes(), ModuleRegistry.Map, out var queries, out var commands);
        Assert.NotEmpty(queries);
        Assert.NotEmpty(commands);

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    internal static List<string> ResultTypeFailures(IEnumerable<Type> types, ModuleMap map, out List<Type> queries, out List<Type> commands)
    {
        var requests = types
            .Where(t => t.IsClass && !t.IsAbstract && !IsCompilerGenerated(t))
            .Select(t => (Request: t, Result: t.GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))?.GetGenericArguments()[0]))
            .Where(r => r.Result is not null)
            .ToList();
        var queryRequests = requests.Where(r => r.Request.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>))).ToList();
        var commandRequests = requests.Where(r => r.Request.GetInterfaces().Contains(typeof(ICommand))).ToList();
        queries = [.. queryRequests.Select(q => q.Request)];
        commands = [.. commandRequests.Select(c => c.Request)];

        return queryRequests
            .Where(q => !QueriesReturningDtos.ContainsKey(q.Request.Name))
            .Where(q => !Leaves(q.Result!).All(t => t.Name.EndsWith("ReadModel", StringComparison.Ordinal) || IsOwnModuleContract(q.Request, t, map)))
            .Select(q => $"{q.Request.Name} returns {q.Result!.Name}; a query returns a ReadModel, or a contract of its own module")
            .Concat(commandRequests
                .Where(c => !Leaves(c.Result!).All(t => t == typeof(Unit) || t.Name.EndsWith("Dto", StringComparison.Ordinal) || IsOwnModuleContract(c.Request, t, map)))
                .Select(c => $"{c.Request.Name} returns {c.Result!.Name}; a command returns a Dto, Unit, or a contract of its own module"))
            .Concat(QueriesReturningDtos.Keys.Where(name => map == ModuleRegistry.Map && queryRequests.All(q => q.Request.Name != name))
                .Select(name => $"{name} is no longer a query; remove it from QueriesReturningDtos"))
            .ToList();
    }

    // A module's handler may return its own contract record (module-authoring skill), never another module's: that one is read through its I<Name>Reads.
    private static bool IsOwnModuleContract(Type request, Type result, ModuleMap map) =>
        map.GetOwningModule(result) is { } module
        && map.IsContractsNamespace(result.Namespace, module)
        && map.GetOwningModule(request) == module;

    private static IEnumerable<Type> Leaves(Type type)
    {
        var inner = Nullable.GetUnderlyingType(type) ?? type;
        return inner.IsGenericType ? inner.GetGenericArguments().SelectMany(Leaves) : [inner];
    }

    // === Custom Convention Specifications ===

    private class MustImplementRequestInterfaceConvention : ConventionSpecification
    {
        protected override string FailureMessage => "must implement IRequest<T>";

        public override ConventionResult IsSatisfiedBy(Type type)
        {
            // IRequest<T> only — the void IRequest path was removed so every command/query flows
            // through the single behavior-running pipeline; commands with no result use IRequest<Unit>.
            var implementsRequest = type.GetInterfaces().Any(i =>
                i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>));

            return implementsRequest
                ? ConventionResult.Satisfied(type.FullName!)
                : ConventionResult.NotSatisfied(type.FullName!,
                    $"{type.Name} must implement IRequest<T> for mediator dispatch (use IRequest<Unit> for no result)");
        }
    }

    private class MustImplementMarkerInterfaceConvention : ConventionSpecification
    {
        private readonly Type _markerInterface;

        public MustImplementMarkerInterfaceConvention(Type markerInterface)
        {
            _markerInterface = markerInterface;
        }

        protected override string FailureMessage => $"must implement {_markerInterface.Name}";

        public override ConventionResult IsSatisfiedBy(Type type)
        {
            return type.GetInterfaces().Any(i => i == _markerInterface)
                ? ConventionResult.Satisfied(type.FullName!)
                : ConventionResult.NotSatisfied(type.FullName!,
                    $"{type.Name} must implement {_markerInterface.Name}");
        }
    }

    private class MustImplementGenericMarkerInterfaceConvention : ConventionSpecification
    {
        private readonly Type _genericInterfaceDefinition;

        public MustImplementGenericMarkerInterfaceConvention(Type genericInterfaceDefinition)
        {
            _genericInterfaceDefinition = genericInterfaceDefinition;
        }

        protected override string FailureMessage => $"must implement {_genericInterfaceDefinition.Name}";

        public override ConventionResult IsSatisfiedBy(Type type)
        {
            return type.GetInterfaces().Any(i =>
                    i.IsGenericType && i.GetGenericTypeDefinition() == _genericInterfaceDefinition)
                ? ConventionResult.Satisfied(type.FullName!)
                : ConventionResult.NotSatisfied(type.FullName!,
                    $"{type.Name} must implement {_genericInterfaceDefinition.Name}");
        }
    }
}
