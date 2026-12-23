using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using Shouldly;
using Grant = ID_Indetails.api.Business.Auth.EffectivePermissions.Grant;
using Override = ID_Indetails.api.Business.Auth.EffectivePermissions.Override;

namespace ID_Indetails.UnitTests.Business;

public class EffectivePermissionsTests
{
    private static readonly Grant[] Catalog =
    [
        new("project:view", null),
        new("invoice:void", null),
        new("work_entry:create", DomainCodes.Design),
        new("material:create", DomainCodes.Execution),
    ];

    private static readonly Grant[] EmployeeGrants =
    [
        new("project:view", null),
        new("work_entry:create", DomainCodes.Design),
        new("material:create", DomainCodes.Execution),
    ];

    private static UserAccess Resolve(string role, string? domain, params Override[] overrides)
        => EffectivePermissions.Resolve(1, role, domain, Catalog, role == RoleCodes.SuperAdmin ? Catalog : EmployeeGrants, overrides);

    [Fact]
    public void Design_user_does_not_get_execution_only_defaults()
        => Resolve(RoleCodes.Employee, DomainCodes.Design).Permissions.ShouldBe(["project:view", "work_entry:create"]);

    [Fact]
    public void Execution_user_does_not_get_design_only_defaults()
        => Resolve(RoleCodes.Employee, DomainCodes.Execution).Permissions.ShouldBe(["material:create", "project:view"]);

    [Fact]
    public void Plain_role_defaults_are_not_a_joker_and_see_only_their_domain()
    {
        var access = Resolve(RoleCodes.Employee, DomainCodes.Design);

        access.IsJoker.ShouldBeFalse();
        access.VisibleDomains.ShouldBe([DomainCodes.Design]);
    }

    [Fact]
    public void A_grant_adds_a_permission_and_makes_a_joker()
    {
        var access = Resolve(RoleCodes.Employee, DomainCodes.Design, new Override("invoice:void", PermissionEffect.Grant));

        access.Permissions.ShouldContain("invoice:void");
        access.IsJoker.ShouldBeTrue();
    }

    [Fact]
    public void A_revoke_removes_a_permission_and_makes_a_joker()
    {
        var access = Resolve(RoleCodes.Employee, DomainCodes.Design, new Override("project:view", PermissionEffect.Revoke));

        access.Permissions.ShouldBe(["work_entry:create"]);
        access.IsJoker.ShouldBeTrue();
    }

    [Fact]
    public void Redundant_overrides_do_not_make_a_joker()
    {
        var access = Resolve(
            RoleCodes.Employee,
            DomainCodes.Design,
            new Override("project:view", PermissionEffect.Grant),
            new Override("invoice:void", PermissionEffect.Revoke));

        access.IsJoker.ShouldBeFalse();
    }

    [Fact]
    public void Holding_a_permission_of_the_other_domain_opens_that_domain()
    {
        var access = Resolve(RoleCodes.Employee, DomainCodes.Design, new Override("material:create", PermissionEffect.Grant));

        access.Permissions.ShouldContain("material:create");
        access.VisibleDomains.ShouldBe([DomainCodes.Design, DomainCodes.Execution]);
        access.CanSee(DomainCodes.Execution).ShouldBeTrue();
    }

    [Fact]
    public void Overrides_for_unknown_permissions_are_ignored()
        => Resolve(RoleCodes.Employee, DomainCodes.Design, new Override("nuke:everything", PermissionEffect.Grant))
            .Permissions.ShouldNotContain("nuke:everything");

    [Fact]
    public void Super_admin_holds_everything_but_logging_hours_and_overrides_never_apply()
    {
        var access = Resolve(RoleCodes.SuperAdmin, null, new Override("invoice:void", PermissionEffect.Revoke));

        access.Permissions.ShouldBe(["invoice:void", "material:create", "project:view"]);
        access.IsJoker.ShouldBeFalse();
        access.VisibleDomains.ShouldBe(DomainCodes.All);
    }

    [Fact]
    public void An_admin_never_logs_hours_whatever_their_grants_say()
    {
        // The admin is given the employee grants here, as if work_entry:create were still among the admin defaults.
        var plain = Resolve(RoleCodes.Admin, DomainCodes.Design);
        var granted = Resolve(RoleCodes.Admin, DomainCodes.Design, new Override("work_entry:create", PermissionEffect.Grant));

        plain.Permissions.ShouldBe(["project:view"]);
        plain.IsJoker.ShouldBeFalse();
        granted.Permissions.ShouldNotContain("work_entry:create");
    }

    [Fact]
    public void Real_catalog_employee_in_design_logs_work_but_never_reports_materials()
    {
        var catalog = PermissionCatalog.Definitions.Select(d => new Grant(d.Code, d.DomainCode)).ToList();
        var employee = catalog.Where(g => PermissionCatalog.Grants[RoleCodes.Employee].Contains(g.Code));

        var design = EffectivePermissions.Resolve(1, RoleCodes.Employee, DomainCodes.Design, catalog, employee, []);

        design.Permissions.ShouldContain(PermissionCodes.WorkEntryCreate);
        design.Permissions.ShouldNotContain(PermissionCodes.MaterialCreate);
        design.Permissions.ShouldNotContain(PermissionCodes.LabourReportCreate);
        design.Permissions.ShouldNotContain(PermissionCodes.SupplierOrderCreate);
    }

    [Fact]
    public void Real_catalog_site_staff_report_labour_and_write_logs_but_record_no_materials()
    {
        var catalog = PermissionCatalog.Definitions.Select(d => new Grant(d.Code, d.DomainCode)).ToList();
        var grants = (string role) => catalog.Where(g => PermissionCatalog.Grants[role].Contains(g.Code));

        var staff = EffectivePermissions.Resolve(1, RoleCodes.Employee, DomainCodes.Execution, catalog, grants(RoleCodes.Employee), []);
        staff.Permissions.ShouldContain(PermissionCodes.LabourReportCreate);
        staff.Permissions.ShouldContain(PermissionCodes.SiteLogCreate);
        staff.Permissions.ShouldNotContain(PermissionCodes.SiteLogViewAll);
        staff.Permissions.ShouldContain(PermissionCodes.SupplierOrderCreate);
        staff.Permissions.ShouldNotContain(PermissionCodes.SupplierOrderManage);
        staff.Permissions.ShouldNotContain(PermissionCodes.MaterialCreate);

        var admin = EffectivePermissions.Resolve(1, RoleCodes.Admin, DomainCodes.Execution, catalog, grants(RoleCodes.Admin), []);
        admin.Permissions.ShouldContain(PermissionCodes.SiteLogViewAll);
        var designAdmin = EffectivePermissions.Resolve(1, RoleCodes.Admin, DomainCodes.Design, catalog, grants(RoleCodes.Admin), []);
        designAdmin.Permissions.ShouldNotContain(PermissionCodes.SiteLogViewAll);
    }

    [Fact]
    public void Website_staff_hold_only_the_website_s_permissions_and_see_only_the_website()
    {
        Grant[] catalog = [new("project:view", null), new("proton:use", null), new("work_entry:create", DomainCodes.Design), new("website:manage", DomainCodes.Website)];

        var access = EffectivePermissions.Resolve(1, RoleCodes.Admin, DomainCodes.Website, catalog, catalog, []);

        access.Permissions.ShouldBe(["website:manage"]);
        access.VisibleDomains.ShouldBe([DomainCodes.Website]);
        access.VisibleBusinesses.ShouldBeEmpty();
    }

    [Fact]
    public void A_website_permission_opens_the_website_to_a_design_admin_without_making_it_a_business_of_theirs()
    {
        Grant[] catalog = [new("project:view", null), new("website:manage", DomainCodes.Website)];

        var access = EffectivePermissions.Resolve(
            1, RoleCodes.Admin, DomainCodes.Design, catalog, [catalog[0]], [new Override("website:manage", PermissionEffect.Grant)]);

        access.Permissions.ShouldBe(["project:view", "website:manage"]);
        access.VisibleDomains.ShouldBe([DomainCodes.Design, DomainCodes.Website]);
        access.VisibleBusinesses.ShouldBe([DomainCodes.Design]);
        access.SeesEveryBusiness.ShouldBeFalse();
    }

    [Fact]
    public void Social_media_staff_draft_and_ask_proton_but_do_not_publish_and_see_only_social_media()
    {
        var catalog = PermissionCatalog.Definitions.Select(d => new Grant(d.Code, d.DomainCode)).ToArray();
        var adminGrants = catalog.Where(g => PermissionCatalog.Grants[RoleCodes.Admin].Contains(g.Code)).ToArray();

        var access = EffectivePermissions.Resolve(1, RoleCodes.Admin, DomainCodes.Social, catalog, adminGrants, []);

        // they see how their own posts do, too, and they ask Proton, which drafts and schedules them
        access.Permissions.ShouldBe(
            [PermissionCodes.SocialManage, PermissionCodes.SocialView, PermissionCodes.SocialAnalyticsView, PermissionCodes.SocialEnquiriesView, PermissionCodes.ProtonUse], ignoreOrder: true);
        // holding Proton opens no business to them
        access.VisibleDomains.ShouldBe([DomainCodes.Social]);
        access.VisibleBusinesses.ShouldBeEmpty();
        access.IsJoker.ShouldBeFalse();
    }

    [Fact]
    public void Proton_is_a_default_of_social_media_s_admins_only_not_of_the_website_s_or_of_an_employee_there()
    {
        var catalog = PermissionCatalog.Definitions.Select(d => new Grant(d.Code, d.DomainCode)).ToArray();
        Grant[] GrantsOf(string role) => catalog.Where(g => PermissionCatalog.Grants[role].Contains(g.Code)).ToArray();

        EffectivePermissions.RoleDefaults(RoleCodes.Admin, DomainCodes.Social, GrantsOf(RoleCodes.Admin)).ShouldContain(PermissionCodes.ProtonUse);
        EffectivePermissions.RoleDefaults(RoleCodes.Admin, DomainCodes.Website, GrantsOf(RoleCodes.Admin)).ShouldNotContain(PermissionCodes.ProtonUse);
        // a service has no employees: the employee role's defaults there stay empty, so nobody is moved into it
        EffectivePermissions.RoleDefaults(RoleCodes.Employee, DomainCodes.Social, GrantsOf(RoleCodes.Employee)).ShouldBeEmpty();
    }

    [Fact]
    public void Lead_search_s_admins_hold_nothing_until_a_super_admin_grants_it()
    {
        var catalog = PermissionCatalog.Definitions.Select(d => new Grant(d.Code, d.DomainCode)).ToArray();
        var adminGrants = catalog.Where(g => PermissionCatalog.Grants[RoleCodes.Admin].Contains(g.Code)).ToArray();

        var access = EffectivePermissions.Resolve(1, RoleCodes.Admin, DomainCodes.Leads, catalog, adminGrants, []);

        access.Permissions.ShouldBeEmpty();
        access.VisibleBusinesses.ShouldBeEmpty();
    }

    [Fact]
    public void A_lead_search_permission_opens_lead_search_to_a_design_admin()
    {
        Grant[] catalog = [new("project:view", null), new("lead_search:view", DomainCodes.Leads)];

        var access = EffectivePermissions.Resolve(
            1, RoleCodes.Admin, DomainCodes.Design, catalog, [catalog[0]], [new Override("lead_search:view", PermissionEffect.Grant)]);

        access.Permissions.ShouldBe(["lead_search:view", "project:view"], ignoreOrder: true);
        access.VisibleDomains.ShouldBe([DomainCodes.Design, DomainCodes.Leads]);
        access.VisibleBusinesses.ShouldBe([DomainCodes.Design]);
    }

    [Fact]
    public void A_social_media_permission_opens_social_media_to_a_design_admin_and_nothing_else()
    {
        Grant[] catalog = [new("project:view", null), new("website:manage", DomainCodes.Website), new("social:publish", DomainCodes.Social)];

        var access = EffectivePermissions.Resolve(
            1, RoleCodes.Admin, DomainCodes.Design, catalog, [catalog[0]], [new Override("social:publish", PermissionEffect.Grant)]);

        access.Permissions.ShouldBe(["project:view", "social:publish"]);
        access.VisibleDomains.ShouldBe([DomainCodes.Design, DomainCodes.Social]);
        access.VisibleBusinesses.ShouldBe([DomainCodes.Design]);
    }
}
