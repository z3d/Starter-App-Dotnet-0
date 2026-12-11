using StarterApp.Application.Data.Configurations;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Data.Configurations;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Domain;

namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Data;

public class BillingDbContext : DbContext
{
    public const string Schema = "billing";

    public BillingDbContext(DbContextOptions<BillingDbContext> options)
        : base(options)
    {
    }

    public DbSet<Invoice> Invoices { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(BillingDbContext).Assembly,
            type => type.Namespace == typeof(InvoiceConfiguration).Namespace);

        // DomainEventsInterceptor writes the events into the outbox in the same save, so the module maps the platform table.
        new OutboxMessageConfiguration().Configure(modelBuilder.Entity<OutboxMessage>());
        modelBuilder.Entity<OutboxMessage>().ToTable("outbox_messages", "public");
    }
}
