using Microsoft.Extensions.Logging;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Data;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Domain;

namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Application;

public record IssueInvoiceCommand(decimal Amount, string Currency) : ICommand, IRequest<InvoiceSummary>;

public class IssueInvoiceCommandHandler : IRequestHandler<IssueInvoiceCommand, InvoiceSummary>
{
    private readonly BillingDbContext _dbContext;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<IssueInvoiceCommandHandler> _logger;

    public IssueInvoiceCommandHandler(BillingDbContext dbContext, ICurrentUser currentUser, ILogger<IssueInvoiceCommandHandler> logger)
    {
        _dbContext = dbContext;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<InvoiceSummary> HandleAsync(IssueInvoiceCommand command, CancellationToken cancellationToken)
    {
        var invoice = new Invoice(_currentUser.TenantId, Money.Create(command.Amount, command.Currency));

        _dbContext.Invoices.Add(invoice);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Issued invoice {InvoiceId}", invoice.Id);

        return new InvoiceSummary(invoice.Id, invoice.Amount.Amount, invoice.Amount.Currency);
    }
}
