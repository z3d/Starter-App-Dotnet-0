namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;

public interface IInvoiceReads
{
    Task<InvoiceSummary?> GetByIdAsync(Guid invoiceId, CancellationToken cancellationToken);
}
