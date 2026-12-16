using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Extensions;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class ProtonOfferConfiguration : IEntityTypeConfiguration<ProtonOffer>
{
    public void Configure(EntityTypeBuilder<ProtonOffer> builder)
    {
        builder.ToTable("proton_offers", t =>
        {
            t.HasCheckConstraint("ck_proton_offers_moment", SnakeCaseEnum.CheckSql<ProtonOfferMoment>("moment"));
            t.HasCheckConstraint("ck_proton_offers_answer", SnakeCaseEnum.CheckSql<ProtonOfferAnswer>("answer"));
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Items).IsRequired().IsLongText();
        builder.Property(x => x.Text).IsRequired().HasMaxLength(ProtonOfferRules.MaxTextLength);
        builder.Property(x => x.Ask).IsRequired().HasMaxLength(ProtonOfferRules.MaxTextLength);

        // a person's offers, newest first: the one still showing, today's count, and what they were told lately
        builder.HasIndex(x => new { x.UserId, x.CreatedAt });

        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Project)
            .WithMany()
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
