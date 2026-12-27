namespace StarterApp.Application.Queries;

public class GetCustomerQuery : IQuery<CustomerReadModel?>, ICacheable, IOwnerScopedRequest
{
    public int Id { get; }
    public string CacheKey => $"Customer:{Id}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(10);
    public TimeSpan CacheRefreshWindow => TimeSpan.FromMinutes(1);

    public GetCustomerQuery(int id)
    {
        Id = id;
    }
}

public class GetCustomerQueryHandler : IRequestHandler<GetCustomerQuery, CustomerReadModel?>
{
    private readonly IDbConnection _connection;
    private readonly IOwnerOnlyPolicy _ownerOnlyPolicy;
    private readonly ILogger<GetCustomerQueryHandler> _logger;

    public GetCustomerQueryHandler(IDbConnection connection, IOwnerOnlyPolicy ownerOnlyPolicy, ILogger<GetCustomerQueryHandler> logger)
    {
        _connection = connection;
        _ownerOnlyPolicy = ownerOnlyPolicy;
        _logger = logger;
    }

    public async Task<CustomerReadModel?> HandleAsync(GetCustomerQuery query, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Handling GetCustomerQuery for customer {Id}", query.Id);
        var ownerScope = _ownerOnlyPolicy.GetRequiredScope();

        var sqlQuery = @"
            SELECT
                id AS ""Id"",
                xmin::text AS ""Version"",
                last_updated AS ""ChangedAt"",
                COALESCE(last_updated_by = @OwnerSubject, false) AS ""ChangedByMe"",
                name AS ""Name"",
                email AS ""Email"",
                date_created AS ""DateCreated"",
                is_active AS ""IsActive""
            FROM customers
            WHERE id = @Id
              AND owner_subject = @OwnerSubject
              AND tenant_id = @TenantId";

        return await PostgresRetryPolicy.ExecuteAsync(
            ct => _connection.QueryFirstOrDefaultAsync<CustomerReadModel>(
                new CommandDefinition(sqlQuery,
                    new { query.Id, ownerScope.OwnerSubject, ownerScope.TenantId },
                    cancellationToken: ct)),
            cancellationToken);
    }
}
