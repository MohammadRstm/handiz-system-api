using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Billing;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Request.Employees;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.DTO.Request.Settings;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>The company area: company settings and facts, money settings, holidays, schedules, and the shared delete.</summary>
public sealed class CompanyResultPlaceCases : IResultPlaceCases
{
    private static readonly ProtonResultPlace CompanySettings = ProtonResultPlace.OnPage(ProtonPage.CompanySettings);

    private static ProtonResultPlace Settings(ProtonSettingsSection section, ProtonDomain? domain = null)
        => new ProtonResultPlace.Surface(new OpenSurfaceInput { Surface = ProtonSurface.SettingsSection, Section = section, Domain = domain });

    private static SaveDomainSettingsRequest Rules(Func<SaveDomainSettingsRequest, SaveDomainSettingsRequest>? change = null)
    {
        var before = new SaveDomainSettingsRequest();
        return change?.Invoke(before) ?? before;
    }

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_company_proton", new CompanyProtonArgs(ProtonCompanySwitch.ProjectFiles, new CompanyProtonSwitchRequest { Enabled = true }, false),
            Done("company_settings", 1), CompanySettings),
        new("propose_company_contact_email", new CompanyContactEmailArgs(new CompanyContactEmailRequest { Email = "a@b.co" }, null),
            Done("company_settings", 1), CompanySettings),
        new("propose_remove_company_logo", new RemoveLogoArgs(4), Done("company_settings", 1), CompanySettings),
        new("propose_company_branding", new BrandingArgs(ProtonBrandingStep.Look, "x", null), Done("company_settings", 1), CompanySettings),
        new("propose_account_label", new AccountLabelArgs(ProtonLabelStep.Create, null, "x", null, null),
            Done("account_label", 3), Settings(ProtonSettingsSection.Labels)),
        new("propose_proton_top_up", new ProtonTopUpArgs(new TopUpProtonBudgetRequest { AmountUsd = 5 }),
            Done("proton_top_up", 1), ProtonResultPlace.OnPage(ProtonPage.ProtonBudget)),
        new("propose_higgsfield_cap", new HiggsfieldCapArgs(new SetHiggsfieldCapRequest { AmountUsd = 50 }),
            Done("higgsfield_cap", 1), ProtonResultPlace.OnPage(ProtonPage.HiggsfieldBudget)),
        new("propose_company_fact", new CompanyFactArgs(new SaveCompanyFactRequest { Text = "We close on Fridays." }, []),
            Done("company_fact", 1), CompanySettings),
        new("propose_forget_company_fact", new ForgetCompanyFactArgs("f1", "We close on Fridays."), Done("company_fact", 1), CompanySettings),
        new("propose_billing_settings", new BillingSettingsArgs("execution", new BillingSettingsChange("HL", 30, null, null), new BillingSettingsChange("HL", 14, null, null)),
            Done("billing_settings", 1), Settings(ProtonSettingsSection.Finance, ProtonDomain.Execution)),
        new("propose_exchange_rate", new ExchangeRateArgs(new AddExchangeRateRequest { Currency = "LBP", RatePerUsd = 90000 }),
            Done("exchange_rate", 2), Settings(ProtonSettingsSection.Finance)),
        new("propose_project_money", new ProjectMoneyArgs(9, new UpdateProjectPaymentRequest { Revenue = 1000, Description = "fix" }, 900),
            Done("project", 9, Project(9)), ProtonResultPlace.Of(ProtonRefType.Project, 9, ProtonProjectSection.Financials)),
        new("propose_overhead", new OverheadArgs(ProtonOverheadStep.Add, null, "Rent", 1, "USD", 500, null),
            Done("overhead", 5), ProtonResultPlace.OnPage(ProtonPage.CompanyExpenses)),
        new("propose_company_cash", new CompanyCashArgs(ProtonCashStep.Opening, 2027, null, false, null, null, null),
            Done("company_cash", 2027), Settings(ProtonSettingsSection.Finance)),
        new("propose_company_settings", new CompanySettingsArgs(new UpdateCompanySettingsRequest(), new UpdateCompanySettingsRequest()),
            Done("company_settings", 1), CompanySettings),
        new("propose_domain_settings", new DomainSettingsArgs("design", Rules(r => r with { AllowOverlap = !r.AllowOverlap }), Rules()),
            Done("domain_settings", 1), Settings(ProtonSettingsSection.Time, ProtonDomain.Design), "entry rules show in Time tracking"),
        new("propose_domain_settings", new DomainSettingsArgs("execution", Rules(r => r with { AutoArchive = !r.AutoArchive }), Rules()),
            Done("domain_settings", 1), Settings(ProtonSettingsSection.Projects, ProtonDomain.Execution), "archiving shows in Projects"),
        new("propose_domain_settings", new DomainSettingsArgs("design", Rules(r => r with { NotifyIdle = !r.NotifyIdle }), Rules()),
            Done("domain_settings", 1), Settings(ProtonSettingsSection.Notifications, ProtonDomain.Design), "notifications show in Notifications"),
        new("propose_holiday", new HolidayArgs(ProtonHolidayStep.Add, null, null, new SaveHolidayRequest { Name = "Eid", Days = [new DateOnly(2027, 3, 11), new DateOnly(2027, 3, 10)] }),
            Done("holiday", 1), new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.CompanyCalendar, Day = new DateOnly(2027, 3, 10) }), "add opens its first day"),
        new("propose_holiday", new HolidayArgs(ProtonHolidayStep.Remove, 1, "x", null),
            Done("holiday", 1), ProtonResultPlace.OnPage(ProtonPage.CompanyCalendar), "a removed holiday has no day"),
        new("propose_expense_category", new ExpenseCategoryArgs("add", "design", null, null, null, null, [], []),
            Done("expense_category", 1), Settings(ProtonSettingsSection.Finance, ProtonDomain.Design)),
        new("propose_logging_reminder", new LoggingReminderArgs(null, [1, 2]),
            Done("hours_reminder", 0), ProtonResultPlace.OnPage(ProtonPage.NotLogging, DomainCodes.Design)),
        new("propose_reopen_month", new ReopenMonthArgs(ProtonReopenStep.Reopen, "2026-11", "x", null),
            Done("reopened_month", 0), Settings(ProtonSettingsSection.Time, ProtonDomain.Design)),
        new("propose_working_time", new WorkingTimeArgs(new SetWorkingTimeRequest()),
            Done("working_time", 1), Settings(ProtonSettingsSection.Time, ProtonDomain.Design)),
        new("propose_schedule", new ScheduleArgs(7, new SetScheduleRequest()), Done("schedule", 7), ProtonResultPlace.OnPage(ProtonPage.Schedules)),
        new("propose_hour_excuse", new HourExcuseArgs(7, null, 3), Done("hour_excuse", 3), ProtonResultPlace.OnPage(ProtonPage.Salaries)),
        new("propose_delete", new DeleteRecordArgs(ProtonDeleteKind.Requirement, 4, 9), Done("requirement", 4),
            ProtonResultPlace.Of(ProtonRefType.Project, 9, ProtonProjectSection.Requirements, spot: ProtonSpot.ProjectRequirements), "a requirement"),
        new("propose_delete", new DeleteRecordArgs(ProtonDeleteKind.ProjectFile, 4, 9), Done("project_file", 4),
            ProtonResultPlace.Of(ProtonRefType.Project, 9, ProtonProjectSection.Files), "a project file"),
        new("propose_delete", new DeleteRecordArgs(ProtonDeleteKind.Meeting, 4, 9), Done("meeting", 4),
            ProtonResultPlace.Of(ProtonRefType.Project, 9, ProtonProjectSection.Meetings, spot: ProtonSpot.ProjectMeetings), "a project's meeting"),
        new("propose_delete", new DeleteRecordArgs(ProtonDeleteKind.Meeting, 4, null), Done("meeting", 4),
            ProtonResultPlace.OnPage(ProtonPage.Meetings), "a general meeting"),
        new("propose_delete", new DeleteRecordArgs(ProtonDeleteKind.Client, 4, null), Done("client", 4),
            ProtonResultPlace.OnPage(ProtonPage.Clients, spot: ProtonSpot.ClientsList), "a client"),
    ];
}
