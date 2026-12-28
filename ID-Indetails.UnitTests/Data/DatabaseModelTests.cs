using ID_Indetails.api.Constants;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Shouldly;

namespace ID_Indetails.UnitTests.Data;

public class DatabaseModelTests
{
    private static IModel Model => ModelTestContext.Model;

    private static IEntityType Entity<T>() => Model.FindEntityType(typeof(T))!;

    private static IReadOnlyList<string> CheckNames<T>()
        => Entity<T>().GetCheckConstraints().Select(c => c.ModelName).ToList();

    [Fact]
    public void Model_has_all_135_tables_with_snake_case_names()
    {
        var tables = Model.GetEntityTypes().Select(e => e.GetTableName()!).ToList();

        tables.Count.ShouldBe(161);
        tables.ShouldAllBe(t => t == t.ToLowerInvariant() && !t.Contains(' '));
    }

    [Fact]
    public void Only_composition_children_cascade_on_delete()
    {
        // Everything else is RESTRICT so history can never be deleted by accident.
        var allowed = new[]
        {
            "client_contacts", "invoice_lines", "invoice_deliveries", "labour_week_days",
            "requirement_assignees", "overhead_amounts", "message_mentions", "message_attachments",
            "user_schedule_days", "hour_excuse_days", "boq_lines", "boq_deliveries",
            // a saved Proton chat's messages are part of it: deleting the chat (by its owner, or for retention) deletes them
            "proton_conversation_messages",
            // a project file's comments go with it when a file clients never saw is deleted
            "project_file_comments",
            // a website project's gallery goes with it
            "website_project_images",
            // a general meeting's people are part of it
            "meeting_attendees",
            // a Design variation order's lines and departments' parts are part of it
            "design_vo_lines", "design_vo_allocations",
            // a project's cost budget versions go with the project (an archived one made by mistake), and a version's lines with it
            "project_budgets", "project_budget_lines",
            // the months an advance takes from are part of it
            "salary_advance_repayments",
            // a custom chat group's members are part of it
            "conversation_members",
            // a company holiday's days are part of it
            "company_holiday_days",
            // a social media post's pictures and places are part of it, and what was made ready of a picture goes with it
            "social_post_media", "social_post_targets", "social_renders",
            // a "Plan with Proton" run's campaigns are part of it
            "social_plan_run_campaigns",
            // a lead's quotes, and what found it, are part of it
            "lead_evidence", "lead_hits",
            // an opportunity's history is part of it
            "opportunity_events",
            // a job's requirements are part of it, and a person's applications go with them when they are deleted
            "job_requirements", "job_applications",
            // a daily log's photos are part of it (the files stay until cleanup finds them unused)
            "site_log_photos",
        };

        var cascading = Model.GetEntityTypes()
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => fk.DeleteBehavior == DeleteBehavior.Cascade)
            .Select(fk => fk.DeclaringEntityType.GetTableName())
            .ToList();

        cascading.ShouldBe(allowed, ignoreOrder: true);
    }

    [Fact]
    public void Every_enum_column_is_limited_by_a_check_constraint()
    {
        foreach (var entity in Model.GetEntityTypes())
        {
            var checks = entity.GetCheckConstraints().Select(c => c.Sql).ToList();
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!);

            foreach (var property in entity.GetProperties().Where(p => p.ClrType.IsEnum))
            {
                var column = property.GetColumnName(table)!;
                checks.ShouldContain(
                    sql => sql.StartsWith($"`{column}` IN ("),
                    $"{entity.GetTableName()}.{column} has no enum CHECK constraint");
            }
        }
    }

    [Fact]
    public void Company_settings_table_can_only_hold_one_row()
    {
        var check = Entity<CompanySettings>().GetCheckConstraints()
            .Single(c => c.ModelName == "ck_company_settings_single_row");

        check.Sql.ShouldBe("`id` = 1");
    }

    [Fact]
    public void No_table_carries_a_tenant_or_company_key()
    {
        var columns = Model.GetEntityTypes()
            .SelectMany(e => e.GetProperties().Select(p => p.GetColumnName()))
            .ToList();

        columns.ShouldNotContain("tenant_id");
        columns.ShouldNotContain("company_id");
    }

    [Fact]
    public void Project_client_must_belong_to_the_same_domain()
    {
        var fk = Entity<Project>().GetForeignKeys()
            .Single(f => f.PrincipalEntityType.ClrType == typeof(Client));

        fk.Properties.Select(p => p.Name).ShouldBe([nameof(Project.ClientId), nameof(Project.DomainCode)]);
        fk.PrincipalKey.Properties.Select(p => p.Name).ShouldBe([nameof(Client.Id), nameof(Client.DomainCode)]);
    }

    [Fact]
    public void Structural_business_rules_are_enforced_by_check_constraints()
    {
        CheckNames<User>().ShouldContain("ck_users_super_admin_has_no_domain");
        CheckNames<User>().ShouldContain("ck_users_active_has_credentials");
        CheckNames<User>().ShouldContain("ck_users_staff_has_no_password");
        CheckNames<Project>().ShouldContain("ck_projects_internal_has_no_client_or_revenue");
        CheckNames<WorkEntry>().ShouldContain("ck_work_entries_ends_after_start");
        CheckNames<Invoice>().ShouldContain("ck_invoices_numbered_when_issued");
        CheckNames<Conversation>().ShouldContain("ck_conversations_shape");
        CheckNames<ProjectMeeting>().ShouldContain("ck_project_meetings_project_or_domain");
        CheckNames<LabourWeek>().ShouldContain("ck_labour_weeks_starts_on_monday");
        CheckNames<LabourWeek>().ShouldContain("ck_labour_weeks_lump_sum_non_negative");
        // a site expense's category is one of Execution's expense categories, checked by the API (23 November 2026)
        CheckNames<SiteExpense>().ShouldNotContain("ck_site_expenses_category");
        CheckNames<ProjectFileComment>().ShouldContain("ck_project_file_comments_fixed");
        CheckNames<PortalComment>().ShouldContain("ck_portal_comments_body_unless_deleted");
        CheckNames<PortalMessage>().ShouldContain("ck_portal_messages_body_unless_deleted");
        CheckNames<ProjectBudgetLine>().ShouldContain("ck_project_budget_lines_one_key");
        CheckNames<ProjectBudgetLine>().ShouldContain("ck_project_budget_lines_amount_non_negative");
        CheckNames<SalaryAdvance>().ShouldContain("ck_salary_advances_given_on");
        CheckNames<SalaryAdvanceRepayment>().ShouldContain("ck_salary_advance_repayments_month");
        CheckNames<ResearchSource>().ShouldContain("ck_research_sources_quote_needs_read");
        CheckNames<LeadSearchSettings>().ShouldContain("ck_lead_search_settings_single_row");
        CheckNames<LeadSearchRun>().ShouldContain("ck_lead_search_runs_lead_with_deeper_look");
        CheckNames<Lead>().ShouldContain("ck_leads_private_person_unnamed");
        // a client with matched leads can still be deleted, so its key sets null, and MySQL then allows no check on it
        Entity<Lead>().GetForeignKeys().Single(fk => fk.Properties[0].Name == nameof(Lead.ClientId)).DeleteBehavior
            .ShouldBe(DeleteBehavior.SetNull);
        CheckNames<Lead>().ShouldNotContain("ck_leads_client_with_match");
    }

    [Fact]
    public void Derived_amounts_are_generated_by_the_database()
    {
        Entity<WorkEntry>().FindProperty(nameof(WorkEntry.DurationMinutes))!.GetComputedColumnSql()
            .ShouldBe("TIMESTAMPDIFF(MINUTE, `started_at`, `ended_at`)");
        Entity<SiteExpense>().FindProperty(nameof(SiteExpense.Total))!.GetComputedColumnSql()
            .ShouldBe("CASE WHEN `quantity` > 0 AND `unit_cost` > 0 THEN ROUND(`quantity` * `unit_cost`, 2) ELSE `amount` END");
        Entity<LabourWeekDay>().FindProperty(nameof(LabourWeekDay.Cost))!.GetComputedColumnSql()
            .ShouldBe("`workers` * `daily_pay`");
    }

    [Fact]
    public void Tokens_are_stored_only_as_unique_hashes()
    {
        foreach (var type in new[] { typeof(RefreshToken), typeof(UserInvitation), typeof(PasswordResetToken), typeof(PortalRefreshToken), typeof(PortalInvitation), typeof(PortalPasswordResetToken) })
        {
            var entity = Model.FindEntityType(type)!;

            entity.GetProperties().Select(p => p.Name).ShouldNotContain("Token");
            entity.GetIndexes().ShouldContain(i =>
                i.IsUnique && i.Properties.Single().Name == "TokenHash");
        }
    }

    [Fact]
    public void Reference_data_is_seeded_from_the_constants()
    {
        Entity<Domain>().GetSeedData().Select(d => d[nameof(Domain.Code)])
            .ShouldBe(DomainCodes.All, ignoreOrder: true);

        Entity<Role>().GetSeedData().Select(r => r[nameof(Role.Code)])
            .ShouldBe(RoleCodes.Paid, ignoreOrder: true);

        Entity<Permission>().GetSeedData().Count()
            .ShouldBe(PermissionCatalog.Definitions.Count);

        Entity<RolePermission>().GetSeedData().Count()
            .ShouldBe(PermissionCatalog.Grants.Sum(g => g.Value.Count));
    }

    [Fact]
    public void Account_labels_start_with_three_unique_names()
    {
        Entity<AccountLabel>().GetSeedData().Select(l => l[nameof(AccountLabel.Name)])
            .ShouldBe(["Concrete", "Finishing", "Permits"], ignoreOrder: true);
        Entity<AccountLabel>().GetIndexes().ShouldContain(i => i.IsUnique && i.Properties.Single().Name == nameof(AccountLabel.Name));
        CheckNames<Project>().ShouldContain("ck_projects_supervision_rate_range");
    }
}
