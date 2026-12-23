using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Extensions;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class SupplierOrderConfiguration : IEntityTypeConfiguration<SupplierOrder>
{
    public void Configure(EntityTypeBuilder<SupplierOrder> builder)
    {
        builder.ToTable("supplier_orders", t => t.HasCheckConstraint("ck_supplier_orders_currency", "`currency` IN ('USD', 'LBP')"));

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Number).IsRequired().HasMaxLength(20);
        builder.Property(x => x.SupplierName).IsRequired().HasMaxLength(SupplierOrderRules.MaxSupplierNameLength);
        builder.Property(x => x.Currency).IsCurrencyCode();
        builder.Property(x => x.Total).HasPrecision(18, 2);
        builder.Property(x => x.Content).IsRequired().IsJson();

        builder.HasIndex(x => x.Number).IsUnique();
        builder.HasIndex(x => new { x.CreatedById, x.CreatedAt });
        builder.HasIndex(x => new { x.ProjectId, x.CreatedAt });

        builder.HasOne(x => x.Project)
            .WithMany()
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.CreatedBy)
            .WithMany()
            .HasForeignKey(x => x.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class SupplierOrderSequenceConfiguration : IEntityTypeConfiguration<SupplierOrderSequence>
{
    public void Configure(EntityTypeBuilder<SupplierOrderSequence> builder)
    {
        builder.ToTable("supplier_order_sequences", t => t.HasCheckConstraint("ck_supplier_order_sequences_number_non_negative", "`last_number` >= 0"));

        builder.HasKey(x => x.Year);

        builder.Property(x => x.Year).ValueGeneratedNever();
    }
}
