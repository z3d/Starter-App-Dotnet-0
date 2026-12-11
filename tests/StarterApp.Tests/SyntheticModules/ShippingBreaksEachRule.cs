using StarterApp.Tests.SyntheticModules.Modules.Billing;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Data.Configurations;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Domain;
using StarterApp.Tests.SyntheticModules.Modules.Shipping.Domain;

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
    public sealed class UsesBillingContracts(IInvoiceReads invoices)
    {
        public Task<InvoiceSummary?> FindAsync(Guid invoiceId, CancellationToken cancellationToken) =>
            invoices.GetByIdAsync(invoiceId, cancellationToken);

        public static IServiceCollection Register(IServiceCollection services) => services.AddBillingModule();
    }

    public sealed class ReachesIntoBilling
    {
        public static Guid IdOf(Invoice invoice) => invoice.Id;
    }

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
            modelBuilder.Entity<Parcel>().ToTable("parcels", "billing");
            modelBuilder.ApplyConfiguration(new InvoiceConfiguration());
        }
    }
}
