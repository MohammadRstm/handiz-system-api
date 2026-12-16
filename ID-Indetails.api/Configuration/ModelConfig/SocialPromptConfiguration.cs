using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class SocialPromptConfiguration : IEntityTypeConfiguration<SocialPrompt>
{
    public void Configure(EntityTypeBuilder<SocialPrompt> builder)
    {
        builder.ToTable("social_prompts", t =>
            t.HasCheckConstraint("ck_social_prompts_kind", SnakeCaseEnum.CheckSql<SocialGenerationKind>("kind")));

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name).HasMaxLength(SocialGenerationRules.MaxPromptNameLength);
        builder.Property(x => x.Text).HasMaxLength(SocialGenerationRules.MaxPromptLength);

        builder.HasIndex(x => new { x.Kind, x.Name }).IsUnique();

        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
    }
}
