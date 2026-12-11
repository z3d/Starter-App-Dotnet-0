using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Domain;

namespace StarterApp.Tests.SyntheticModules.Modules.Billing.Data.Configurations;

public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("invoices");
        builder.HasKey(i => i.Id);

        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(OwnershipDefaults.MaxTenantIdLength)
            .IsRequired();

        builder.OwnsOne(i => i.Amount, amount =>
        {
            amount.Property(m => m.Amount).HasColumnName("amount").HasPrecision(18, 2);
            amount.Property(m => m.Currency).HasColumnName("currency").HasMaxLength(3);
        });

        builder.Property(i => i.DateCreated).HasColumnName("date_created");
        builder.Property(i => i.LastUpdated).HasColumnName("last_updated");
        builder.Property(i => i.RowVersion).HasColumnName("xmin").IsRowVersion();

        builder.HasIndex(i => i.TenantId).HasDatabaseName("ix_invoices_tenant_id");
    }
}
