
namespace StarterApp.Tests.Consistency;

/// <summary>
/// Cohort definition for query handlers. Queries use Dapper + IDbConnection (not EF Core),
/// return either a single read-model, a plain list, or a paged response, and may opt in
/// to caching via <c>ICacheable</c> on the query type.
/// </summary>
/// <remarks>
/// The feature set intentionally differs from the command-handler cohort. Queries don't
/// have ILogger or ICacheInvalidator dependencies in this codebase and don't load entities
/// via EF — so those features would be constant and add no signal. Instead the query
/// cohort tracks list-vs-single shape, pagination, cache opt-in, and SQL JOIN count —
/// the dimensions where query handlers actually vary.
/// </remarks>
public class QueryHandlerCohort : ICohortDefinition<QueryHandlerFingerprint>
{
    private static readonly Assembly ApplicationAssembly = typeof(StarterApp.Application.IApplicationMarker).Assembly;

    public string CohortName => "QueryHandlers";

    /// <summary>
    /// Must match docs/exemplars/query-handlers/README.md.
    /// </summary>
    public IReadOnlyList<string> ExemplarTypeNames =>
    [
        "GetProductByIdQueryHandler",
        "GetAllProductsQueryHandler",
        "GetOrdersByCustomerQueryHandler",
        "GetOrderByIdQueryHandler"
    ];

    public IReadOnlyList<Type> DiscoverTypes()
    {
        return ApplicationAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("QueryHandler"))
            .Where(t => t.GetInterfaces().Any(i =>
                i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)))
            .OrderBy(t => t.Name)
            .ToList();
    }

    public QueryHandlerFingerprint Extract(Type type)
    {
        var ctor = type.GetConstructors().FirstOrDefault();
        var ctorParams = ctor?.GetParameters() ?? [];

        var (queryType, responseType) = ResolveRequestHandlerTypes(type);

        return new QueryHandlerFingerprint
        {
            TypeName = type.Name,
            IlByteSize = IlInspector.SumIlByteSize(type),
            ConstructorDependencyCount = ctorParams.Length,
            HasPagination = HasPaginationShape(queryType, responseType),
            IsCacheable = queryType is not null && queryType.GetInterfaces().Any(i => i.Name == "ICacheable"),
            ReturnsList = ReturnsListShape(responseType),
            JoinCount = IlInspector.CountSubstringInStringLiterals(type, "JOIN")
                + IlInspector.CountSubstringInStringLiterals(type, "APPLY")
                + IlInspector.CountSubstringInStringLiterals(type, "LATERAL"),
            SqlStatementCount = IlInspector.CountSubstringInStringLiterals(type, "SELECT")
        };
    }

    private static (Type? Query, Type? Response) ResolveRequestHandlerTypes(Type handlerType)
    {
        var iface = handlerType.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>));

        if (iface is null)
            return (null, null);

        var args = iface.GetGenericArguments();
        return (args[0], args[1]);
    }

    private static bool IsPagedResponseType(Type? responseType) =>
        responseType is { IsGenericType: true } &&
        responseType.GetGenericTypeDefinition() == typeof(PagedResponse<>);

    private static bool HasPaginationShape(Type? queryType, Type? responseType)
    {
        if (IsPagedResponseType(responseType))
            return true;

        if (queryType is null)
            return false;

        return queryType.GetProperty("Page") is not null
            && queryType.GetProperty("PageSize") is not null;
    }

    private static bool ReturnsListShape(Type? responseType)
    {
        if (responseType is null)
            return false;

        if (IsPagedResponseType(responseType))
            return true;

        if (!responseType.IsGenericType)
            return false;

        var gtd = responseType.GetGenericTypeDefinition();
        return gtd == typeof(IReadOnlyList<>) || gtd == typeof(IReadOnlyCollection<>)
            || gtd == typeof(IEnumerable<>) || gtd == typeof(List<>);
    }
}
