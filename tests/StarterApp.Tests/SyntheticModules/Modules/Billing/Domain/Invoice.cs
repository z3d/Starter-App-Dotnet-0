using StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;

namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Domain;

public class Invoice : AggregateRoot
{
    public Guid Id { get; private set; }
    public string TenantId { get; private set; } = string.Empty;
    public Money Amount { get; private set; } = null!;
    public DateTimeOffset DateCreated { get; private set; }
    public DateTimeOffset LastUpdated { get; private set; }
    public uint RowVersion { get; private set; }

    protected Invoice()
    {
    }

    public Invoice(string tenantId, Money amount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(amount);
        if (amount.Amount <= 0)
            throw new DomainRuleException("An invoice is for a positive amount.");

        Id = Guid.CreateVersion7();
        TenantId = tenantId;
        Amount = amount;
    }

    internal override void RecordCreation() =>
        RaiseDomainEvent(new InvoiceIssuedDomainEvent(Id, TenantId, Amount.Amount, Amount.Currency));
}
