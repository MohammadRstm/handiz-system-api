using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class SocialPostConfiguration : IEntityTypeConfiguration<SocialPost>
{
    public void Configure(EntityTypeBuilder<SocialPost> builder)
    {
        builder.ToTable("social_posts", t =>
        {
            t.HasCheckConstraint("ck_social_posts_status", SnakeCaseEnum.CheckSql<SocialPostStatus>("status"));
            // a draft has no time yet; once it is scheduled or has gone out, it has one
            t.HasCheckConstraint(
                "ck_social_posts_scheduled_at",
                "`status` IN ('draft', 'awaiting_approval') OR `scheduled_at` IS NOT NULL");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Caption).IsRequired().HasColumnType("text");
        builder.Property(x => x.Pillar).HasMaxLength(40);

        // the calendar's and the publishing job's searches
        builder.HasIndex(x => new { x.Status, x.ScheduledAt });
        builder.HasIndex(x => new { x.DeletedAt, x.CreatedAt });

        foreach (var person in new[] { nameof(SocialPost.CreatedById), nameof(SocialPost.UpdatedById), nameof(SocialPost.SubmittedById), nameof(SocialPost.ApprovedById), nameof(SocialPost.AiLabelSetById) })
        {
            builder.HasOne<User>().WithMany().HasForeignKey(person).OnDelete(DeleteBehavior.Restrict);
        }

        builder.HasOne<SocialCampaign>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(x => x.Media).WithOne().HasForeignKey(m => m.PostId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.Targets).WithOne(t => t.Post).HasForeignKey(t => t.PostId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class SocialPostMediaConfiguration : IEntityTypeConfiguration<SocialPostMedia>
{
    public void Configure(EntityTypeBuilder<SocialPostMedia> builder)
    {
        builder.ToTable("social_post_media");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.AltText).HasMaxLength(1000);

        // a library item is in a post once
        builder.HasIndex(x => new { x.PostId, x.AssetId }).IsUnique();

        builder.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Renders).WithOne().HasForeignKey(r => r.PostMediaId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class SocialPostTargetConfiguration : IEntityTypeConfiguration<SocialPostTarget>
{
    public void Configure(EntityTypeBuilder<SocialPostTarget> builder)
    {
        builder.ToTable("social_post_targets", t =>
        {
            t.HasCheckConstraint("ck_social_post_targets_placement", SnakeCaseEnum.CheckSql<SocialPlacement>("placement"));
            t.HasCheckConstraint("ck_social_post_targets_status", SnakeCaseEnum.CheckSql<SocialTargetStatus>("status"));
            t.HasCheckConstraint("ck_social_post_targets_attempts", "`attempts` >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Caption).HasColumnType("text");
        builder.Property(x => x.Progress).HasColumnType("text");
        builder.Property(x => x.ExternalId).HasMaxLength(100);
        builder.Property(x => x.Permalink).HasMaxLength(500);
        builder.Property(x => x.ErrorMessage).HasMaxLength(500);

        // a post goes to a placement of an account once
        builder.HasIndex(x => new { x.PostId, x.AccountId, x.Placement }).IsUnique();
        builder.HasIndex(x => x.Status);

        builder.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class SocialRenderConfiguration : IEntityTypeConfiguration<SocialRender>
{
    public void Configure(EntityTypeBuilder<SocialRender> builder)
    {
        builder.ToTable("social_renders", t =>
        {
            t.HasCheckConstraint("ck_social_renders_shape", SnakeCaseEnum.CheckSql<SocialShape>("shape"));
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.StorageKey).IsRequired().HasMaxLength(255);
        builder.Property(x => x.DesignState).HasColumnType("mediumtext");

        builder.HasIndex(x => new { x.PostMediaId, x.Shape }).IsUnique();
        builder.HasIndex(x => x.StorageKey).IsUnique();
    }
}
