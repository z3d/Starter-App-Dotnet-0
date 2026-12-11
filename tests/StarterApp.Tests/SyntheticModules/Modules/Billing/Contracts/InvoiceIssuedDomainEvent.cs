namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;

public sealed class InvoiceIssuedDomainEvent : DomainEvent
{
    public const string Contract = "invoice.issued.v1";

    public InvoiceIssuedDomainEvent(Guid invoiceId, string tenantId, decimal amount, string currency)
    {
        InvoiceId = invoiceId;
        TenantId = tenantId;
        Amount = amount;
        Currency = currency;
    }

    public override string EventType => Contract;
    public Guid InvoiceId { get; }
    public string TenantId { get; }
    public decimal Amount { get; }
    public string Currency { get; }
}
