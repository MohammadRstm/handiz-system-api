using System.Reflection;
using System.Text.RegularExpressions;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Extensions;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Agent;
using ID_Indetails.api.Proton.Tools;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>Guarantees about the tool set as a whole: read-only, authorized like the API, and without the excluded data.</summary>
public class ProtonToolCatalogTests
{
    private static readonly Type[] ToolTypes = ProtonTestTools.Types;

    private static readonly IReadOnlyList<IProtonTool> Tools = ProtonTestTools.All;

    [Fact]
    public void Every_tool_is_registered_once_with_a_unique_snake_case_name()
    {
        var registered = new ServiceCollection().AddProton()
            .Where(d => d.ServiceType == typeof(IProtonTool))
            .Select(d => d.ImplementationType!)
            .ToList();

        registered.ShouldBe(ToolTypes, ignoreOrder: true);
        Tools.Select(t => t.Name).ShouldBeUnique();
        Tools.ShouldAllBe(t => Regex.IsMatch(t.Name, "^[a-z][a-z_]{2,40}$"));
        Tools.ShouldAllBe(t => t.Description.Length > 20);
    }

    [Fact]
    public void The_core_set_kept_out_of_tool_search_is_made_of_real_reads_and_moves()
    {
        ProtonToolSearch.Core.ShouldBeSubsetOf(Tools.Select(t => t.Name));
        Tools.Where(t => ProtonToolSearch.Core.Contains(t.Name)).ShouldAllBe(t => !(t is IProtonActionTool));
    }

    [Fact]
    public void Every_tool_inherits_the_permission_policies_of_a_GET_endpoint()
    {
        foreach (var tool in Tools)
        {
            tool.Endpoint.Policies.ShouldNotBeEmpty(tool.Name);
            tool.Endpoint.Policies.ShouldAllBe(p => p.StartsWith(AuthorizationPolicies.PermissionPrefix), tool.Name);
        }

        // The mirror reads the real attributes, including a class-level one…
        ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Summary)).Policies
            .ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.FinancialView]);
        // …all of an action's attributes, which must all pass…
        ProtonEndpoint.Of<ActivityController>(nameof(ActivityController.Today)).Policies.Count.ShouldBe(2);
        // …and keeps reads and writes apart: a read tool can't stand in for anything that writes, nor an action for a read.
        Should.Throw<InvalidOperationException>(() => ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Create)));
        Should.Throw<InvalidOperationException>(() => ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Get)));
    }

    /// <summary>Only action tools touch write endpoints, and only the approved low/medium-risk ones, never money or deletion.</summary>
    [Fact]
    public void Only_action_tools_stand_in_for_write_endpoints_and_money_and_deletes_only_in_their_families()
    {
        foreach (var tool in Tools)
        {
            // besides the actions, only the user's own yes or no to a card, which stand in for its two buttons
            tool.Endpoint.Writes.ShouldBe(tool is IProtonActionTool or IProtonDecisionTool, tool.Name);
            // a tool that runs at once proposes nothing, so it isn't named as if it did
            (tool is IProtonActionTool).ShouldBe(tool.Name.StartsWith("propose_") || tool is IProtonActionTool { RunsAtOnce: true }, tool.Name);
            (tool.Name.StartsWith("propose_") && tool is IProtonActionTool { RunsAtOnce: true }).ShouldBeFalse(tool.Name);
        }

        // only what the owner decided needs no card: scheduling social media posts, with a notice (business-rules-review S11),
        // and media made inside a "Plan with Proton" run given money for it (S26)
        var atOnce = Tools.OfType<IProtonActionTool>().Where(t => t.RunsAtOnce).ToList();
        atOnce.Select(t => t.Name).ShouldBe(["schedule_social_posts", "schedule_social_campaign", "make_social_media"], ignoreOrder: true);
        atOnce.ShouldAllBe(t => ProtonCoverage.FamilyOf(t.Name) == ProtonFamily.Social && ProtonCoverage.NeedsOwnWords(t.Name));

        string[] money =
        [
            PermissionCodes.FinancialView, PermissionCodes.InvoiceCreate, PermissionCodes.InvoiceSend, PermissionCodes.InvoiceVoid,
            PermissionCodes.PaymentRecord, PermissionCodes.PaymentVoid, PermissionCodes.ExpenseManage, PermissionCodes.EmployeePayManage,
            PermissionCodes.ProjectPricingManage, PermissionCodes.BillingSettingsManage, PermissionCodes.ExchangeRateManage,
        ];
        // the actions that exist are exactly the ones the coverage registry lists as built, second ways included (see ProtonCoverageTests)
        var actions = Tools.OfType<IProtonActionTool>().ToList();
        actions.Select(a => a.Name).ShouldBe(
            ProtonCoverage.Entries.Concat(ProtonCoverage.SecondWays).Where(e => e.Kind == ProtonCoverageKind.Action).Select(e => e.Tool!).Distinct(), ignoreOrder: true);
        // a delete or a money write only ever in its own family, which is off until switched on (decisions 4 and 5); the
        // person's own work entry is the exception: it is restored from My work within the edit window; so is signing out one of their own phones, which they sign in on again (Access)
        foreach (var action in actions)
        {
            var family = ProtonCoverage.FamilyOf(action.Name);
            // deleting a cost or a material is a money change: off with the Money family
            if (action.Endpoint.Name.Contains("Delete", StringComparison.OrdinalIgnoreCase) && action.Endpoint.Name is not ("WorkEntries.Delete" or "Devices.Delete"))
            {
                family.ShouldBeOneOf(ProtonFamily.Deletes, ProtonFamily.Money);
            }

            if (action.Endpoint.Policies.Any(p => money.Any(m => p.Contains(m))))
            {
                family.ShouldBe(ProtonFamily.Money, action.Name);
            }
        }
    }

    /// <summary>
    /// A card is answered in the user's own words through exactly two tools, held to the Confirm and Cancel endpoints'
    /// own policies and never behind a search: a yes is acted on before anything else is read.
    /// </summary>
    [Fact]
    public void A_card_is_answered_in_words_through_its_two_buttons_endpoints()
    {
        var decisions = Tools.OfType<IProtonDecisionTool>().ToList();
        decisions.Select(d => (d.Name, d.Confirms, d.Endpoint.Name)).ShouldBe(
            [(ConfirmActionTool.ToolName, true, "Proton.Confirm"), (CancelActionTool.ToolName, false, "Proton.Cancel")], ignoreOrder: true);
        decisions.ShouldAllBe(d => ProtonToolSearch.Core.Contains(d.Name));
        decisions.ShouldAllBe(d => d.Endpoint.Policies.SequenceEqual(new[] { AuthorizationPolicies.PermissionPrefix + PermissionCodes.ProtonUse }));
        // the words that answer are the user's, quoted: both tools ask for them
        decisions.ShouldAllBe(d => d.InputSchema["properties"]!.AsObject().ContainsKey("user_said"));
    }

    /// <summary>
    /// Proton may weigh a change as small enough to do with no card (do_now) only where the server would let it: the
    /// everyday actions. A tool that sends, deletes, moves money or changes access or rules doesn't even offer it.
    /// </summary>
    [Fact]
    public void Only_everyday_actions_offer_to_run_with_no_card()
    {
        foreach (var action in Tools.OfType<IProtonActionTool>())
        {
            var offers = action.InputSchema["properties"]!.AsObject().ContainsKey("do_now");
            offers.ShouldBe(ProtonCoverage.MayRunWithoutCard(action.Name), action.Name);
            if (offers)
            {
                ProtonCoverage.FamilyOf(action.Name).ShouldBe(ProtonFamily.Core, action.Name);
                ProtonCoverage.TierOf(action.Name).ShouldBe(ProtonTier.Standard, action.Name);
                ProtonCoverage.SendsOutside(action.Name).ShouldBeFalse(action.Name);
            }
        }

        Tools.OfType<IProtonActionTool>().Count(a => ProtonCoverage.MayRunWithoutCard(a.Name)).ShouldBeGreaterThan(20);
        // a tool nobody classified is strong: it never runs without a card
        ProtonCoverage.MayRunWithoutCard("propose_something_new").ShouldBeFalse();
    }

    /// <summary>The analytical tools are reads like the rest; the ones loading every project's money count against the per-question limit.</summary>
    [Fact]
    public void The_analytical_tools_only_read_and_the_heavy_ones_are_marked()
    {
        string[] analytical = ["compare_work", "compare_money", "review_project", "get_company_summary", "summarize_changes", "get_attention"];
        var tools = Tools.Where(t => analytical.Contains(t.Name)).ToList();

        tools.Select(t => t.Name).ShouldBe(analytical, ignoreOrder: true);
        tools.ShouldAllBe(t => !t.Endpoint.Writes);
        // UI tools only ask the app to open what the user may already open: reads too, never a write
        string[] ui = ["open_record", "open_page", "open_surface", "set_preference", "offer_choices", "suggest_replies", "refresh_page", "present_data", "show_evidence"];
        Tools.Where(t => ui.Contains(t.Name)).Select(t => t.Name).ShouldBe(ui, ignoreOrder: true);
        Tools.Where(t => ui.Contains(t.Name)).ShouldAllBe(t => !t.Endpoint.Writes && !t.Heavy);
        Tools.Where(t => t.Heavy).Select(t => t.Name)
            .ShouldBe(["compare_money", "get_money_by_month", "review_project", "get_company_summary", "get_attention",
                // a business's whole billing, and both businesses' money month by month
                "get_billing_overview", "get_company_by_month",
                // a file, a discussion or the website's visitors: each can be large, or asks Google
                "read_project_file", "read_discussion", "get_website_analytics",
                // Financial Intelligence across a domain: every project's money, every expense, or every hour priced
                "detect_project_financial_risks", "analyze_expense_trends", "analyze_labor_costs",
                // every project with a cost budget, with all its money
                "get_budget_overview",
                // a business's projects or money together: every project's money, for each interval asked for
                "analyze_money", "compare_projects", "simulate_business_scenario",
                // every Design employee's days against their schedules, for up to 3 months, or the months to come
                "find_unusual_hours", "forecast_team_capacity",
                // the company's cash ahead: both businesses' billing and the overview's months
                "forecast_company_cash",
                // the pipeline: both businesses' billing, their sent BOQs and Lead Search's leads
                "read_pipeline",
                // every Design employee's hours ledger for a month
                "analyze_employee_utilization",
                // a business's people: every Design employee's hours ledger for 4 weeks, or every site's staff
                "analyze_team_workload",
                // up to four of the social media library's pictures or videos, read from storage and sent to the model
                "look_at_social_pictures",
                // a work entry's attached file, and up to six of a site's daily log photos, read from storage and sent to the model
                "read_work_entry_file", "look_at_site_photos",
                // a project's recent work, requirements, files, client discussion and meetings together
                "get_project_work"], ignoreOrder: true);
    }

    [Fact]
    public void Tools_whose_result_has_to_be_weighed_bring_in_the_analysis_model()
    {
        var analysis = Tools.Where(t => t.Analyzes).ToList();

        // A look at one project, what needs attention and a month's totals are told as they are: a common question must not
        // cost what an analysis does. One that puts several of them together is caught by how many it needed. Sums on what was
        // found (a rate, a share, a what-if by hand) are analysis; a plain total (add_up) isn't.
        analysis.Select(t => t.Name).ShouldBe(["compare_money", "compare_projects", "analyze_money", "get_budget_overview",
            "analyze_expense_trends", "analyze_labor_costs", "analyze_employee_utilization", "analyze_team_workload",
            "detect_project_financial_risks", "find_unusual_hours", "forecast_company_cash", "forecast_team_capacity",
            "simulate_business_scenario", "simulate_project_financial_scenario", "calculate"], ignoreOrder: true);
        analysis.ShouldAllBe(t => !t.Endpoint.Writes);
    }

    [Fact]
    public void Every_input_schema_is_an_object_the_model_can_fill()
    {
        foreach (var tool in Tools)
        {
            var schema = tool.InputSchema;
            schema["type"]!.ToString().ShouldContain("object", customMessage: tool.Name);
            schema["properties"].ShouldNotBeNull(tool.Name);
        }

        Tools.Single(t => t.Name == "find").InputSchema["required"]!.AsArray().Select(r => r!.ToString()).ShouldBe(["text"]);
        // descriptions name period values exactly as the schema spells them
        Tools.Single(t => t.Name == "summarize_changes").InputSchema.ToJsonString().ShouldContain("\"last7_days\"");
    }

    /// <summary>
    /// Pay, rates, admin salaries (and the net profit that reveals them), bank details and secrets never reach the model:
    /// not in what tools return, nor in proposal previews and stored arguments (which go back to the model), nor in UI
    /// commands.
    /// </summary>
    [Fact]
    public void No_tool_output_can_carry_the_excluded_fields()
    {
        string[] excluded =
        [
            "HourlyRate", "OvertimeRate", "LabourCost", "LabourByPerson", "CostPerHour", "AdminSalaries",
            "UnconvertedAdminSalaries", "FixedSalaries", "UnconvertedFixedSalaries", "PaidLeave", "UnconvertedPaidLeave",
            "OvertimePremium", "UnconvertedOvertimePremium",
            "NetProfit", "CurrentPay", "Pay", "PayHistory", "Salary", "BankAccount",
            "BankName", "Iban", "Swift", "PasswordHash", "Token", "ApiKey",
        ];
        // A site crew's daily pay is a site cost, already shown to anyone who sees the project (decision 13).
        // Whether someone's time away is paid is a yes or no the user gives, never an amount.
        string[] payAllowed = ["DailyPay", "PayGap"];
        string[] namespaces = ["ID_Indetails.api.Proton.Tools", "ID_Indetails.api.Proton.Actions", "ID_Indetails.api.Proton.Ui"];
        var outputs = typeof(IProtonTool).Assembly.GetTypes()
            .Where(t => namespaces.Contains(t.Namespace) && !typeof(IProtonTool).IsAssignableFrom(t) && !t.Name.EndsWith("Input")
                && !t.Name.Contains('<'));

        var properties = new HashSet<string>();
        var seen = new HashSet<Type>();
        foreach (var type in outputs)
        {
            Collect(type, properties, seen);
        }

        properties.Intersect(excluded).ShouldBeEmpty();
        // any other pay field ("BasePay", "PayRate"…) needs a decision too: "Pay" as a word, not "Payment"
        properties.Where(p => Regex.IsMatch(p, "Pay(?![a-z])") && !payAllowed.Contains(p)).ShouldBeEmpty();
    }

    /// <summary>
    /// A row about one person carries their hours, never money: a person's cost beside their hours is their hourly cost,
    /// whatever the field is called ("Cost" alone passes the list above).
    /// </summary>
    [Fact]
    public void No_row_about_one_person_carries_money()
    {
        string[] namespaces = ["ID_Indetails.api.Proton.Tools", "ID_Indetails.api.Proton.Actions", "ID_Indetails.api.Proton.Ui"];
        var personRows = typeof(IProtonTool).Assembly.GetTypes()
            .Where(t => namespaces.Contains(t.Namespace) && !typeof(IProtonTool).IsAssignableFrom(t) && !t.Name.EndsWith("Input")
                && !t.Name.Contains('<')
                && (Regex.IsMatch(t.Name, "Person|People|Member|Contributor") || t.GetProperty("Person") is not null))
            .ToList();

        personRows.Select(t => t.Name).ShouldContain(nameof(DepartmentPersonRow));
        // utilization names each Design employee: their hours only
        personRows.Select(t => t.Name).ShouldContain(nameof(UtilizationPersonRow));
        // workload names each person and their level: hours and what is due only
        personRows.Select(t => t.Name).ShouldContain(nameof(WorkloadPersonRow));
        foreach (var type in personRows)
        {
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .Where(name => Regex.IsMatch(name, Money))
                .ShouldBeEmpty(type.Name);
        }
    }

    private const string Money = "Cost|Labour|Rate|Amount|Usd|Revenue|Profit|Budget";

    /// <summary>
    /// Utilization names people, so nothing in it, down to each person's hours and project mix, carries money or pay
    /// (the owner's 11 Nov decision: per-person hours for report:view holders, never their cost).
    /// </summary>
    [Fact]
    public void The_utilization_output_carries_hours_and_no_money()
    {
        var properties = new HashSet<string>();
        var types = new HashSet<Type>();
        Collect(typeof(EmployeeUtilization), properties, types);

        types.ShouldContain(typeof(UtilizationPersonRow));
        types.ShouldContain(typeof(UtilizationHours));
        types.ShouldContain(typeof(UtilizationProjectShare));
        types.ShouldContain(typeof(UtilizationDepartmentRow));
        properties.ShouldContain(nameof(UtilizationHours.UtilizationPct));
        // "Utilization" itself must never read as money
        Regex.IsMatch(nameof(UtilizationHours.UtilizationPct), Money).ShouldBeFalse();
        properties.Where(name => Regex.IsMatch(name, Money + "|Pay(?![a-z])|Salary|Short|MadeUp|Deduct")).ShouldBeEmpty();
    }

    /// <summary>
    /// Workload names people and says who is overloaded and who has room (the owner's 15 Dec decision): hours, what is
    /// due and the rules behind each level, never money or pay, and no score of a person.
    /// </summary>
    [Fact]
    public void The_workload_output_carries_hours_and_rules_and_no_money()
    {
        var properties = new HashSet<string>();
        var types = new HashSet<Type>();
        Collect(typeof(TeamWorkload), properties, types);

        types.ShouldContain(typeof(WorkloadPersonRow));
        types.ShouldContain(typeof(WorkloadHours));
        types.ShouldContain(typeof(WorkloadProjectRow));
        types.ShouldContain(typeof(WorkloadSign));
        properties.ShouldContain(nameof(WorkloadSign.Fact));
        properties.ShouldContain(nameof(WorkloadSign.Rule));
        properties.Where(name => Regex.IsMatch(name, Money + "|Pay(?![a-z])|Salary|Short|MadeUp|Deduct|Score|Productiv|Performance")).ShouldBeEmpty();
    }

    /// <summary>
    /// The pipeline mirrors its endpoint (financial:view and company:view), reads both businesses so it is heavy and found
    /// through tool search, and takes nothing.
    /// </summary>
    /// <summary>What was changed through Proton: for everyone who uses it, never heavy, found through tool search.</summary>
    [Fact]
    public void The_changes_tool_mirrors_its_endpoint_and_is_deferred()
    {
        var tool = Tools.Single(t => t.Name == "list_proton_changes");

        tool.Endpoint.Name.ShouldBe($"Proton.{nameof(ProtonController.Changes)}");
        tool.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.ProtonUse]);
        tool.Endpoint.Writes.ShouldBeFalse();
        tool.Heavy.ShouldBeFalse();
        ProtonToolSearch.Core.ShouldNotContain(tool.Name);
    }

    /// <summary>The work the user handed out: their own requirements given to others, for those who hand work out.</summary>
    [Fact]
    public void The_handed_out_tool_mirrors_its_endpoint_and_is_deferred()
    {
        var tool = Tools.Single(t => t.Name == "read_handed_out_work");

        tool.Endpoint.Name.ShouldBe($"MyWork.{nameof(MyWorkController.HandedOut)}");
        tool.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.RequirementManage]);
        tool.Endpoint.Writes.ShouldBeFalse();
        tool.Heavy.ShouldBeFalse();
        ProtonToolSearch.Core.ShouldNotContain(tool.Name);
    }

    [Fact]
    public void The_pipeline_tool_mirrors_its_endpoint_and_is_deferred_and_heavy()
    {
        var pipeline = Tools.Single(t => t.Name == "read_pipeline");

        pipeline.Endpoint.Name.ShouldBe($"FinanceInsights.{nameof(FinanceInsightsController.Pipeline)}");
        pipeline.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.FinancialView,
            AuthorizationPolicies.PermissionPrefix + PermissionCodes.CompanyView], ignoreOrder: true);
        pipeline.Endpoint.Writes.ShouldBeFalse();
        pipeline.Heavy.ShouldBeTrue();
        ProtonToolSearch.Core.ShouldNotContain(pipeline.Name);
        (pipeline.InputSchema["properties"]?.AsObject().Count ?? 0).ShouldBe(0);
    }

    /// <summary>
    /// Workload mirrors its endpoint (report:view, either business), reads a whole business so it is heavy and found
    /// through tool search, and needs nothing: a business, a department or one person narrow it.
    /// </summary>
    [Fact]
    public void The_workload_tool_mirrors_its_endpoint_and_is_deferred_and_heavy()
    {
        var workload = Tools.Single(t => t.Name == "analyze_team_workload");

        workload.Endpoint.Name.ShouldBe($"Reports.{nameof(ReportsController.Workload)}");
        workload.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.ReportView]);
        workload.Endpoint.Writes.ShouldBeFalse();
        workload.Heavy.ShouldBeTrue();
        workload.OnlyInDomain.ShouldBeNull();
        ProtonToolSearch.Core.ShouldNotContain(workload.Name);
        (workload.InputSchema["required"]?.AsArray().Count ?? 0).ShouldBe(0);
        workload.InputSchema["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["domain", "department_id", "person_id"], ignoreOrder: true);
    }

    /// <summary>
    /// Financial Intelligence carries money, so it names no one: nothing its tools return, Design's departments included,
    /// puts a person beside a figure (the plan's principle 4). A new insight output joins the roots here.
    /// </summary>
    [Fact]
    public void The_financial_intelligence_outputs_name_no_person()
    {
        var properties = new HashSet<string>();
        var types = new HashSet<Type>();
        foreach (var root in new[] { typeof(ProjectFinancialSummary), typeof(ProjectScenario), typeof(ProjectRiskRegister), typeof(ExpenseTrends), typeof(LabourInsight), typeof(ProjectCostBudget), typeof(BudgetOverview), typeof(DomainExpenseList) })
        {
            Collect(root, properties, types);
        }

        types.ShouldContain(typeof(InsightDepartmentRow));
        types.ShouldContain(typeof(BridgeRow));
        types.ShouldContain(typeof(InsightRiskProject));
        types.ShouldContain(typeof(InsightRisk));
        types.ShouldContain(typeof(ExpenseMonth));
        types.ShouldContain(typeof(ExpenseAnomaly));
        types.ShouldContain(typeof(LabourFigures));
        types.ShouldContain(typeof(LabourMonthRow));
        types.ShouldContain(typeof(LabourProjectRow));
        types.ShouldContain(typeof(LabourDepartmentRow));
        types.ShouldContain(typeof(BudgetLineRow));
        types.ShouldContain(typeof(BudgetVersionRow));
        types.ShouldContain(typeof(BudgetOverviewRow));
        types.ShouldContain(typeof(ExpenseEntryRow));
        foreach (var type in types)
        {
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                // an expense names no supplier and no one who added it
                .Where(name => Regex.IsMatch(name, "Person|People|Member|Contributor|Employee|User|Staff|Owner|Who|By$|Supplier|Vendor|Added"))
                .ShouldBeEmpty(type.Name);
        }
    }

    /// <summary>
    /// A domain's risks and spending read every project's money: financial:view from their endpoints, heavy, found
    /// through tool search, and the business is optional (a user who sees one has it chosen for them).
    /// </summary>
    [Fact]
    public void The_domain_insight_tools_mirror_their_endpoints_and_are_deferred_and_heavy()
    {
        var financialView = AuthorizationPolicies.PermissionPrefix + PermissionCodes.FinancialView;
        var risks = Tools.Single(t => t.Name == "detect_project_financial_risks");
        var expenses = Tools.Single(t => t.Name == "analyze_expense_trends");

        risks.Endpoint.Name.ShouldBe($"FinanceInsights.{nameof(FinanceInsightsController.Risks)}");
        expenses.Endpoint.Name.ShouldBe($"FinanceInsights.{nameof(FinanceInsightsController.Expenses)}");
        foreach (var tool in new[] { risks, expenses })
        {
            tool.Endpoint.Policies.ShouldBe([financialView], tool.Name);
            tool.Endpoint.Writes.ShouldBeFalse(tool.Name);
            tool.Heavy.ShouldBeTrue(tool.Name);
            tool.OnlyInDomain.ShouldBeNull(tool.Name);
            ProtonToolSearch.Core.ShouldNotContain(tool.Name);
            (tool.InputSchema["required"]?.AsArray().Count ?? 0).ShouldBe(0, tool.Name);
        }

        risks.InputSchema["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["domain", "limit", "offset"], ignoreOrder: true);
        expenses.InputSchema["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["domain", "months"], ignoreOrder: true);
    }

    /// <summary>
    /// Design's labour and its employees' utilization: Design only (Execution logs no hours), heavy, found through tool
    /// search, with nothing required. Labour is money (financial:view); utilization is hours (report:view, admins too).
    /// </summary>
    [Fact]
    public void The_labour_and_utilization_tools_mirror_their_endpoints_and_are_design_only_deferred_and_heavy()
    {
        var labour = Tools.Single(t => t.Name == "analyze_labor_costs");
        var utilization = Tools.Single(t => t.Name == "analyze_employee_utilization");

        labour.Endpoint.Name.ShouldBe($"FinanceInsights.{nameof(FinanceInsightsController.Labour)}");
        labour.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.FinancialView]);
        utilization.Endpoint.Name.ShouldBe($"Reports.{nameof(ReportsController.Utilization)}");
        utilization.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.ReportView]);
        foreach (var tool in new[] { labour, utilization })
        {
            tool.Endpoint.Writes.ShouldBeFalse(tool.Name);
            tool.Heavy.ShouldBeTrue(tool.Name);
            tool.OnlyInDomain.ShouldBe(DomainCodes.Design, tool.Name);
            ProtonToolSearch.Core.ShouldNotContain(tool.Name);
            (tool.InputSchema["required"]?.AsArray().Count ?? 0).ShouldBe(0, tool.Name);
        }

        // Design is the only business with labour: there is no business to choose
        labour.InputSchema["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["months"]);
        utilization.InputSchema["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["month"]);
    }

    /// <summary>Both read one project's money: financial:view from the endpoint, not heavy, and only the summary sent up front.</summary>
    [Fact]
    public void The_financial_intelligence_tools_mirror_financial_view_and_only_the_summary_is_core()
    {
        var financialView = AuthorizationPolicies.PermissionPrefix + PermissionCodes.FinancialView;
        var summary = Tools.Single(t => t.Name == "get_project_financial_summary");
        var scenario = Tools.Single(t => t.Name == "simulate_project_financial_scenario");

        summary.Endpoint.Policies.ShouldBe([financialView]);
        scenario.Endpoint.Policies.ShouldBe([financialView]);
        ProtonToolSearch.Core.ShouldContain(summary.Name);
        ProtonToolSearch.Core.ShouldNotContain(scenario.Name);
        scenario.InputSchema["required"]!.AsArray().Select(r => r!.ToString()).ShouldBe(["project_id"]);
    }

    /// <summary>
    /// A project's cost budget is money: financial:view from its endpoint, one project so not heavy, found through tool
    /// search, and a version never says who set it (no one beside an amount).
    /// </summary>
    [Fact]
    public void The_budget_tool_mirrors_its_endpoint_and_is_deferred()
    {
        var budget = Tools.Single(t => t.Name == "get_project_budget");

        budget.Endpoint.Name.ShouldBe($"ProjectBudgets.{nameof(ProjectBudgetsController.Get)}");
        budget.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.FinancialView]);
        budget.Endpoint.Writes.ShouldBeFalse();
        budget.Heavy.ShouldBeFalse();
        ProtonToolSearch.Core.ShouldNotContain(budget.Name);
        budget.InputSchema["required"]!.AsArray().Select(r => r!.ToString()).ShouldBe(["project_id"]);
        typeof(BudgetVersionRow).GetProperties().Select(p => p.Name).ShouldNotContain("SetByName");
    }

    /// <summary>
    /// Every project's budget, and the entries behind a business's spending, are money read across projects: the same
    /// financial:view as the pages that show it, writing nothing, found through tool search.
    /// </summary>
    [Theory]
    [InlineData("get_budget_overview", $"ProjectBudgets.{nameof(ProjectBudgetsController.Get)}", true)]
    [InlineData("list_domain_expenses", $"Finance.{nameof(FinanceController.Costs)}", false)]
    [InlineData("analyze_money", $"Finance.{nameof(FinanceController.Summary)}", true)]
    [InlineData("simulate_business_scenario", $"Finance.{nameof(FinanceController.Projects)}", true)]
    public void The_reads_across_projects_need_financial_view_and_are_deferred(string name, string endpoint, bool heavy)
    {
        var tool = Tools.Single(t => t.Name == name);

        tool.Endpoint.Name.ShouldBe(endpoint);
        tool.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + PermissionCodes.FinancialView]);
        tool.Endpoint.Writes.ShouldBeFalse();
        tool.Heavy.ShouldBe(heavy);
        ProtonToolSearch.Core.ShouldNotContain(name);
        (tool.InputSchema["required"]?.AsArray().Count ?? 0).ShouldBe(0);
    }

    /// <summary>
    /// The flexible reads of hours need the work report's permission and hold no money; the comparison of projects is open
    /// to whoever sees the project list, and leaves out the money and hours they may not see.
    /// </summary>
    [Theory]
    [InlineData("analyze_hours", $"Reports.{nameof(ReportsController.Work)}", PermissionCodes.ReportView, typeof(HoursAnalysis))]
    [InlineData("find_unusual_hours", $"Reports.{nameof(ReportsController.Work)}", PermissionCodes.ReportView, typeof(UnusualHours))]
    [InlineData("forecast_team_capacity", $"Reports.{nameof(ReportsController.Workload)}", PermissionCodes.ReportView, typeof(TeamCapacity))]
    [InlineData("compare_projects", $"Projects.{nameof(ProjectsController.List)}", PermissionCodes.ProjectView, null)]
    public void The_flexible_reads_keep_their_endpoints_permission_and_hours_hold_no_money(string name, string endpoint, string permission, Type? hoursOnly)
    {
        var tool = Tools.Single(t => t.Name == name);

        tool.Endpoint.Name.ShouldBe(endpoint);
        tool.Endpoint.Policies.ShouldBe([AuthorizationPolicies.PermissionPrefix + permission]);
        tool.Endpoint.Writes.ShouldBeFalse();
        ProtonToolSearch.Core.ShouldNotContain(name);
        (tool.InputSchema["required"]?.AsArray().Count ?? 0).ShouldBe(0);
        if (hoursOnly is not null)
        {
            var properties = new HashSet<string>();
            Collect(hoursOnly, properties, []);
            properties.ShouldNotBeEmpty();
            properties.ShouldAllBe(p => !System.Text.RegularExpressions.Regex.IsMatch(p, "Cost|Usd|Pay|Salary|Rate|Price|Profit"));
        }
    }

    private static void Collect(Type type, HashSet<string> properties, HashSet<Type> seen)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                Collect(argument, properties, seen);
            }

            return;
        }

        if (!type.Namespace?.StartsWith("ID_Indetails.api") == true || type.IsEnum || !seen.Add(type))
        {
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            properties.Add(property.Name);
            Collect(property.PropertyType, properties, seen);
        }
    }
}
