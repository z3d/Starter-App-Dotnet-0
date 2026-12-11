namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Application;

public record IssueInvoiceCommand(decimal Amount, string Currency) : ICommand, IRequest<Contracts.InvoiceSummary>;

public class IssueInvoiceCommandHandler : IRequestHandler<IssueInvoiceCommand, Contracts.InvoiceSummary>
{
    private readonly Data.BillingDbContext _dbContext;
    private readonly ICurrentUser _currentUser;
    private readonly Microsoft.Extensions.Logging.ILogger<IssueInvoiceCommandHandler> _logger;

    public IssueInvoiceCommandHandler(Data.BillingDbContext dbContext, ICurrentUser currentUser, Microsoft.Extensions.Logging.ILogger<IssueInvoiceCommandHandler> logger)
    {
        _dbContext = dbContext;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<Contracts.InvoiceSummary> HandleAsync(IssueInvoiceCommand command, CancellationToken cancellationToken)
    {
        var invoice = new Domain.Invoice(_currentUser.TenantId, Money.Create(command.Amount, command.Currency));

        _dbContext.Invoices.Add(invoice);
        await _dbContext.SaveChangesAsync(cancellationToken);

        Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(_logger, "Issued invoice {InvoiceId}", invoice.Id);

        return new Contracts.InvoiceSummary(invoice.Id, invoice.Amount.Amount, invoice.Amount.Currency);
    }
}
