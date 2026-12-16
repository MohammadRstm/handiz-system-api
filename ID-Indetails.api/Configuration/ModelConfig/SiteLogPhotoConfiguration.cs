using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class SiteLogPhotoConfiguration : IEntityTypeConfiguration<SiteLogPhoto>
{
    public void Configure(EntityTypeBuilder<SiteLogPhoto> builder)
    {
        builder.ToTable("site_log_photos");

        builder.HasKey(x => new { x.SiteLogId, x.FileId });

        builder.HasIndex(x => x.FileId);

        builder.HasOne(x => x.SiteLog)
            .WithMany(x => x.Photos)
            .HasForeignKey(x => x.SiteLogId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.File)
            .WithMany()
            .HasForeignKey(x => x.FileId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
