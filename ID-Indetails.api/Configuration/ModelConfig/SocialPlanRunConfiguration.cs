using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class SocialPlanRunConfiguration : IEntityTypeConfiguration<SocialPlanRun>
{
    public void Configure(EntityTypeBuilder<SocialPlanRun> builder)
    {
        builder.ToTable("social_plan_runs", t =>
        {
            t.HasCheckConstraint("ck_social_plan_runs_status", SnakeCaseEnum.CheckSql<SocialPlanRunStatus>("status"));
            t.HasCheckConstraint("ck_social_plan_runs_period", "`date_to` >= `date_from`");
            t.HasCheckConstraint("ck_social_plan_runs_media_limit_non_negative", "`media_limit_usd` >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.CostUsd).HasPrecision(12, 6);
        builder.Property(x => x.MediaLimitUsd).HasPrecision(10, 2);

        // the run going on, and the latest one
        builder.HasIndex(x => new { x.Status, x.CreatedAt });

        builder.HasMany(x => x.Campaigns).WithOne().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.StartedById).OnDelete(DeleteBehavior.Restrict);
    }
}

public class SocialPlanRunCampaignConfiguration : IEntityTypeConfiguration<SocialPlanRunCampaign>
{
    public void Configure(EntityTypeBuilder<SocialPlanRunCampaign> builder)
    {
        builder.ToTable("social_plan_run_campaigns", t =>
        {
            t.HasCheckConstraint("ck_social_plan_run_campaigns_status", SnakeCaseEnum.CheckSql<SocialPlanCampaignStatus>("status"));
            t.HasCheckConstraint("ck_social_plan_run_campaigns_posts_non_negative", "`posts_scheduled` >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.CostUsd).HasPrecision(12, 6);
        builder.Property(x => x.Error).HasMaxLength(SocialPlanRules.MaxErrorLength);
        builder.Property(x => x.Summary).HasMaxLength(SocialPlanRules.MaxSummaryLength);

        builder.HasIndex(x => new { x.RunId, x.Position }).IsUnique();
        // the estimate reads the latest finished campaigns
        builder.HasIndex(x => x.FinishedAt);

        builder.HasOne<SocialCampaign>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Restrict);
    }
}
