namespace StarterApp.Application.Queries;

public class GetCustomersQuery : IQuery<IEnumerable<CustomerReadModel>>, IOwnerScopedRequest
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    public string? Search { get; set; }
}

public class GetCustomersQueryHandler : IRequestHandler<GetCustomersQuery, IEnumerable<CustomerReadModel>>
{
    private readonly IDbConnection _connection;
    private readonly IOwnerOnlyPolicy _ownerOnlyPolicy;
    private readonly ILogger<GetCustomersQueryHandler> _logger;

    public GetCustomersQueryHandler(IDbConnection connection, IOwnerOnlyPolicy ownerOnlyPolicy, ILogger<GetCustomersQueryHandler> logger)
    {
        _connection = connection;
        _ownerOnlyPolicy = ownerOnlyPolicy;
        _logger = logger;
    }

    public async Task<IEnumerable<CustomerReadModel>> HandleAsync(GetCustomersQuery query, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Handling GetCustomersQuery (page {Page}, size {PageSize})", query.Page, query.PageSize);

        var offset = (query.Page - 1) * query.PageSize;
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
            WHERE owner_subject = @OwnerSubject
              AND tenant_id = @TenantId
              AND (@Search::text IS NULL OR strpos(lower(name || ' ' || email), lower(@Search)) > 0)
            ORDER BY id
            LIMIT @FetchSize OFFSET @Offset";

        return await PostgresRetryPolicy.ExecuteAsync(
            ct => _connection.QueryAsync<CustomerReadModel>(
                new CommandDefinition(sqlQuery,
                    new { ownerScope.OwnerSubject, ownerScope.TenantId, Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(), Offset = offset, FetchSize = query.PageSize + 1 },
                    cancellationToken: ct)),
            cancellationToken);
    }
}
