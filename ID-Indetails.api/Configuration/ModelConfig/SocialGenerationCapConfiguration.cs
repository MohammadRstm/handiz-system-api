using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class SocialGenerationCapConfiguration : IEntityTypeConfiguration<SocialGenerationCap>
{
    public void Configure(EntityTypeBuilder<SocialGenerationCap> builder)
    {
        builder.ToTable("social_generation_caps", t =>
            t.HasCheckConstraint("ck_social_generation_caps_amount", "`amount_usd` >= 0"));

        builder.HasKey(x => x.Id);

        builder.Property(x => x.AmountUsd).HasPrecision(12, 2);
        builder.Property(x => x.Note).HasMaxLength(200);

        // the cap in force: the newest row starting on or before a month
        builder.HasIndex(x => new { x.Month, x.Id });

        builder.HasOne(x => x.SetBy)
            .WithMany()
            .HasForeignKey(x => x.SetById)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
