namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Data;

public class BillingDbContext : DbContext
{
    public const string Schema = "billing";

    public BillingDbContext(DbContextOptions<BillingDbContext> options)
        : base(options)
    {
    }

    public DbSet<Domain.Invoice> Invoices { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(BillingDbContext).Assembly,
            type => type.Namespace == typeof(Configurations.InvoiceConfiguration).Namespace);

        // DomainEventsInterceptor writes the events into the outbox in the same save, so the module maps the platform table.
        new StarterApp.Application.Data.Configurations.OutboxMessageConfiguration().Configure(modelBuilder.Entity<StarterApp.Application.Infrastructure.Outbox.OutboxMessage>());
        modelBuilder.Entity<StarterApp.Application.Infrastructure.Outbox.OutboxMessage>().ToTable("outbox_messages", "public");
    }
}
