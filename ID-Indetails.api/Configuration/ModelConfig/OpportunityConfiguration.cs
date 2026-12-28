using ID_Indetails.api.Business.LeadSearch;
using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ID_Indetails.api.Configuration.ModelConfig;

public class OpportunityConfiguration : IEntityTypeConfiguration<Opportunity>
{
    public void Configure(EntityTypeBuilder<Opportunity> builder)
    {
        builder.ToTable("opportunities", t =>
        {
            t.HasCheckConstraint("ck_opportunities_service", SnakeCaseEnum.CheckSql<LeadService>("service"));
            t.HasCheckConstraint("ck_opportunities_source", SnakeCaseEnum.CheckSql<OpportunitySource>("source"));
            t.HasCheckConstraint("ck_opportunities_stage", SnakeCaseEnum.CheckSql<OpportunityStage>("stage"));
            t.HasCheckConstraint("ck_opportunities_lost_reason", SnakeCaseEnum.CheckSql<OpportunityLostReason>("lost_reason"));
            t.HasCheckConstraint("ck_opportunities_lost_with_reason", "(`stage` = 'lost') = (`lost_reason` IS NOT NULL)");
            t.HasCheckConstraint("ck_opportunities_closed_with_date", "(`stage` IN ('won', 'lost')) = (`closed_at` IS NOT NULL)");
            t.HasCheckConstraint("ck_opportunities_date_with_step", "`next_step_on` IS NULL OR `next_step` IS NOT NULL");
            // "won has a client" and "made from one record at most" are the API's: MySQL allows no check on a column
            // whose key sets null
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name).IsRequired().HasMaxLength(OpportunityRules.MaxNameLength);
        builder.Property(x => x.Organisation).IsRequired().HasMaxLength(LeadSearchRules.MaxOrganisationLength);
        builder.Property(x => x.Market).HasMaxLength(2).IsFixedLength();
        builder.Property(x => x.City).HasMaxLength(LeadSearchRules.MaxCityLength);
        builder.Property(x => x.IntroducedBy).HasMaxLength(OpportunityRules.MaxIntroducedByLength);
        builder.Property(x => x.NextStep).HasMaxLength(OpportunityRules.MaxNextStepLength);
        builder.Property(x => x.ContactName).HasMaxLength(OpportunityRules.MaxContactNameLength);
        builder.Property(x => x.ContactRole).HasMaxLength(OpportunityRules.MaxContactRoleLength);
        builder.Property(x => x.ContactEmail).HasMaxLength(OpportunityRules.MaxContactEmailLength);
        builder.Property(x => x.ContactPhone).HasMaxLength(OpportunityRules.MaxContactPhoneLength);

        builder.HasIndex(x => new { x.Stage, x.NextStepOn });
        builder.HasIndex(x => new { x.OwnerId, x.Stage });
        // each lead, enquiry and ad lead makes one opportunity
        builder.HasIndex(x => x.LeadId).IsUnique();
        builder.HasIndex(x => x.WebsiteEnquiryId).IsUnique();
        builder.HasIndex(x => x.SocialLeadId).IsUnique();

        builder.HasOne<Lead>().WithMany().HasForeignKey(x => x.LeadId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<WebsiteEnquiry>().WithMany().HasForeignKey(x => x.WebsiteEnquiryId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<SocialLead>().WithMany().HasForeignKey(x => x.SocialLeadId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
    }
}

public class OpportunityEventConfiguration : IEntityTypeConfiguration<OpportunityEvent>
{
    public void Configure(EntityTypeBuilder<OpportunityEvent> builder)
    {
        builder.ToTable("opportunity_events", t =>
        {
            t.HasCheckConstraint("ck_opportunity_events_kind", SnakeCaseEnum.CheckSql<OpportunityEventKind>("kind"));
            t.HasCheckConstraint("ck_opportunity_events_from_stage", SnakeCaseEnum.CheckSql<OpportunityStage>("from_stage"));
            t.HasCheckConstraint("ck_opportunity_events_to_stage", SnakeCaseEnum.CheckSql<OpportunityStage>("to_stage"));
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Text).HasMaxLength(OpportunityRules.MaxEventTextLength);

        builder.HasIndex(x => new { x.OpportunityId, x.CreatedAt });
        // what reached each stage in a month
        builder.HasIndex(x => new { x.ToStage, x.CreatedAt });

        builder.HasOne<Opportunity>().WithMany(x => x.Events).HasForeignKey(x => x.OpportunityId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ById).OnDelete(DeleteBehavior.Restrict);
    }
}
