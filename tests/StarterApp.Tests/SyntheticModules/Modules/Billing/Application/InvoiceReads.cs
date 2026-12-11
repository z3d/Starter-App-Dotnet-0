namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Application;

public sealed class InvoiceReads : Contracts.IInvoiceReads
{
    private readonly System.Data.IDbConnection _connection;

    public InvoiceReads(System.Data.IDbConnection connection)
    {
        _connection = connection;
    }

    public Task<Contracts.InvoiceSummary?> GetByIdAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id AS InvoiceId, amount AS Amount, currency AS Currency
            FROM billing.invoices
            WHERE id = @Id
            """;

        return StarterApp.Application.Infrastructure.Persistence.PostgresRetryPolicy.ExecuteAsync(
            ct => Dapper.SqlMapper.QuerySingleOrDefaultAsync<Contracts.InvoiceSummary>(_connection, new Dapper.CommandDefinition(sql, new { Id = invoiceId }, cancellationToken: ct)),
            cancellationToken);
    }
}
