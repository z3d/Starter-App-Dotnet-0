namespace StarterApp.Tests.SyntheticModules.Modules.Shipping.Contracts
{
    internal sealed class ParcelSummary
    {
        public string Reference { get; set; } = string.Empty;

        public int Weight = 1;
    }
}

namespace StarterApp.Tests.SyntheticModules.Modules.Shipping.Domain
{
    public class Parcel
    {
        public Guid Id { get; private set; } = Guid.CreateVersion7();
    }

    public sealed class ParcelLostDomainEvent : DomainEvent
    {
        public override string EventType => "parcel.lost.v1";
    }
}

namespace StarterApp.Tests.SyntheticModules.Modules.Shipping.Application
{
    public sealed class UsesBillingContracts(Billing.Contracts.IInvoiceReads invoices)
    {
        public Task<Billing.Contracts.InvoiceSummary?> FindAsync(Guid invoiceId, CancellationToken cancellationToken) =>
            invoices.GetByIdAsync(invoiceId, cancellationToken);

        public static IServiceCollection Register(IServiceCollection services) => Billing.BillingModule.AddBillingModule(services);
    }

    public sealed class ReachesIntoBilling
    {
        public static Guid IdOf(Billing.Domain.Invoice invoice) => invoice.Id;
    }

    public sealed record TrackParcelQuery(Guid ParcelId) : IQuery<Contracts.ParcelSummary?>;

    public sealed record FindInvoiceForParcelQuery(Guid ParcelId) : IQuery<Billing.Contracts.InvoiceSummary?>;

    public sealed record InvoiceParcelCommand(Guid ParcelId) : ICommand, IRequest<List<Billing.Contracts.InvoiceSummary>>;

    public static class ReadsBillingTables
    {
        public static string OwnSql() => "SELECT id FROM shipping.parcels WHERE id = @Id";

        public static string CrossSchemaSql() => "SELECT id FROM billing.invoices WHERE id = @Id";
    }
}

namespace StarterApp.Tests.SyntheticModules.Modules.Shipping.Data
{
    public class ShippingDbContext(DbContextOptions<ShippingDbContext> options) : DbContext(options)
    {
        public const string Schema = "shipping";

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.HasDefaultSchema(Schema);
            modelBuilder.Entity<Domain.Parcel>().ToTable("parcels", "billing");
            modelBuilder.ApplyConfiguration(new Billing.Data.Configurations.InvoiceConfiguration());
        }
    }
}
