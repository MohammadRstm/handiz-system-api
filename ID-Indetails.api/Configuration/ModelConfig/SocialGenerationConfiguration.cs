using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class SocialGenerationConfiguration : IEntityTypeConfiguration<SocialGeneration>
{
    public void Configure(EntityTypeBuilder<SocialGeneration> builder)
    {
        builder.ToTable("social_generations", t =>
        {
            t.HasCheckConstraint("ck_social_generations_kind", SnakeCaseEnum.CheckSql<SocialGenerationKind>("kind"));
            t.HasCheckConstraint("ck_social_generations_status", SnakeCaseEnum.CheckSql<SocialGenerationStatus>("status"));
            t.HasCheckConstraint("ck_social_generations_money", "`estimate_usd` >= 0 AND `cost_usd` >= 0");
            t.HasCheckConstraint("ck_social_generations_duration", "`duration_seconds` IS NULL OR `duration_seconds` > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Preset).HasMaxLength(40);
        builder.Property(x => x.Note).HasMaxLength(SocialGenerationRules.MaxNoteLength);
        builder.Property(x => x.Prompt).HasMaxLength(SocialGenerationRules.MaxPromptLength);
        builder.Property(x => x.EndpointId).HasMaxLength(120);
        builder.Property(x => x.ExternalRequestId).HasMaxLength(120);
        builder.Property(x => x.EstimateUsd).HasPrecision(12, 6);
        builder.Property(x => x.CostUsd).HasPrecision(12, 6);
        builder.Property(x => x.Error).HasMaxLength(SocialGenerationRules.MaxErrorLength);

        builder.HasIndex(x => x.SubmitKey).IsUnique();
        // the worker's queue, and what is being made
        builder.HasIndex(x => new { x.Status, x.Id });
        // the month's spending, and the newest first
        builder.HasIndex(x => x.CreatedAt);

        builder.HasOne<SocialAsset>().WithMany().HasForeignKey(x => x.SourceAssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SocialAsset>().WithMany().HasForeignKey(x => x.SecondAssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SocialAsset>().WithMany().HasForeignKey(x => x.ResultAssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.Restrict);
        // a run's spending on media, and what it made
        builder.HasOne<SocialPlanRun>().WithMany().HasForeignKey(x => x.PlanRunId).OnDelete(DeleteBehavior.Restrict);
    }
}
