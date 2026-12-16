using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class ProtonCommitmentConfiguration : IEntityTypeConfiguration<ProtonCommitment>
{
    public void Configure(EntityTypeBuilder<ProtonCommitment> builder)
    {
        builder.ToTable("proton_commitments", t =>
        {
            t.HasCheckConstraint("ck_proton_commitments_kind", SnakeCaseEnum.CheckSql<ProtonCommitmentKind>("kind"));
            t.HasCheckConstraint("ck_proton_commitments_status", SnakeCaseEnum.CheckSql<ProtonCommitmentStatus>("status"));
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Text).IsRequired().HasMaxLength(ProtonCommitmentRules.MaxTextLength);

        // a person's open commitments, soonest first
        builder.HasIndex(x => new { x.UserId, x.Status, x.DueAt });
        // the minute check for what has fallen due
        builder.HasIndex(x => new { x.Status, x.DueAt });

        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Project)
            .WithMany()
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.Client)
            .WithMany()
            .HasForeignKey(x => x.ClientId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
