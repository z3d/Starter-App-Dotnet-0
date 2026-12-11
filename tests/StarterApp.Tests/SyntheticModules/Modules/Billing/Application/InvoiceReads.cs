using System.Data;
using Dapper;
using StarterApp.Application.Infrastructure.Persistence;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;

namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Application;

public sealed class InvoiceReads : IInvoiceReads
{
    private readonly IDbConnection _connection;

    public InvoiceReads(IDbConnection connection)
    {
        _connection = connection;
    }

    public Task<InvoiceSummary?> GetByIdAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id AS InvoiceId, amount AS Amount, currency AS Currency
            FROM billing.invoices
            WHERE id = @Id
            """;

        return PostgresRetryPolicy.ExecuteAsync(
            ct => _connection.QuerySingleOrDefaultAsync<InvoiceSummary>(new CommandDefinition(sql, new { Id = invoiceId }, cancellationToken: ct)),
            cancellationToken);
    }
}
