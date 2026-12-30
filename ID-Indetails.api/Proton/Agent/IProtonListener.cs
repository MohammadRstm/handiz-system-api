namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// What a live interface hears while Proton answers: what it is doing, in a fixed phrase per tool, and the answer as it
/// is written. The JSON endpoint has no listener and gets the whole reply at the end.
/// </summary>
public interface IProtonListener
{
    /// <param name="tool">The tool's name on screen (<see cref="ProtonToolNames"/>); null for one that isn't shown.</param>
    Task StatusAsync(string phrase, string? tool, CancellationToken cancellationToken);

    /// <param name="trip">Which model call wrote it: text from an earlier call is replaced by a later one's.</param>
    Task DeltaAsync(int trip, string text, CancellationToken cancellationToken);

    /// <summary>The page behind the answer, once a question, as soon as it is chosen: the app can open it while the answer is written. The reply has it too.</summary>
    Task EvidenceAsync(Ui.ProtonEvidence evidence, CancellationToken cancellationToken);
}

/// <summary>
/// The status line for a tool: always one of these fixed phrases, never the tool's input or anything it read, so a
/// status can't carry data the answer wouldn't.
/// </summary>
public static class ProtonStatus
{
    private static readonly Dictionary<string, string> Phrases = new(StringComparer.Ordinal)
    {
        ["find"] = "Looking it up…",
        ["list_projects"] = "Going through the projects…",
        ["get_project"] = "Looking at the project…",
        ["review_project"] = "Reviewing the project…",
        ["get_project_requirements"] = "Checking the requirements…",
        ["get_project_team"] = "Checking who worked on it…",
        ["get_attention"] = "Checking what needs attention…",
        ["get_company_summary"] = "Putting a summary together…",
        ["summarize_changes"] = "Looking at what changed…",
        ["compare_work"] = "Comparing the hours…",
        ["compare_money"] = "Comparing the figures…",
        ["analyze_hours"] = "Going through the hours…",
        ["find_unusual_hours"] = "Looking for anything unusual in the hours…",
        ["forecast_team_capacity"] = "Working out the hours ahead…",
        ["analyze_money"] = "Going through the money…",
        ["compare_projects"] = "Setting the projects side by side…",
        ["simulate_business_scenario"] = "Working out the what-if…",
        ["get_money_by_month"] = "Reading the money month by month…",
        ["get_project_financial_summary"] = "Working out where the profit comes from…",
        ["simulate_project_financial_scenario"] = "Simulating the change…",
        ["detect_project_financial_risks"] = "Checking the projects for financial risks…",
        ["forecast_company_cash"] = "Working out the months ahead…",
        ["read_pipeline"] = "Going through the pipeline…",
        ["read_handed_out_work"] = "Checking the work you handed out…",
        ["list_proton_changes"] = "Looking at what I changed…",
        ["analyze_expense_trends"] = "Going through the spending month by month…",
        ["analyze_labor_costs"] = "Adding up the labour by month and department…",
        ["analyze_employee_utilization"] = "Comparing logged hours with expected hours…",
        ["analyze_team_workload"] = "Seeing who is stretched and who has room…",
        ["get_project_budget"] = "Checking the budget against the cost so far…",
        ["get_budget_overview"] = "Checking every project's budget…",
        ["list_domain_expenses"] = "Going through the expenses…",
        ["get_opportunities"] = "Looking at the opportunity board…",
        ["get_leads"] = "Going through the leads…",
        ["get_lead_searches"] = "Checking the lead searches…",
        ["get_my_permissions"] = "Checking what your access includes…",
        ["open_record"] = "Opening it…",
        ["open_page"] = "Opening it…",
        ["offer_choices"] = "Lining up the options…",
        ["suggest_replies"] = "Thinking of next steps…",
        ["refresh_page"] = "Refreshing the page…",
        ["show_spot"] = "Finding it on the page…",
        ["show_evidence"] = "Finding the page that shows it…",
        ["present_data"] = "Laying out the figures…",
        ["calculate"] = "Doing the sums…",
        ["add_up"] = "Doing the sums…",
        ["fill_form"] = "Filling in the form…",
        ["open_surface"] = "Opening it…",
        ["save_to_memory"] = "Making a note of it…",
        [ProtonToolNames.WebSearch] = "Searching the web…",
        [ProtonToolNames.WebFetch] = "Reading a web page…",
    };

    public const string Default = "Looking into it…";

    /// <summary>The answer is written and being read once more against its lookups.</summary>
    public const string SecondLook = "Checking the answer…";

    public static string Of(string tool)
        => Phrases.TryGetValue(tool, out var phrase) ? phrase
            : tool.StartsWith("propose_", StringComparison.Ordinal) ? "Preparing the change…"
            : tool.StartsWith("schedule_social_", StringComparison.Ordinal) ? "Scheduling the posts…"
            : Reads(tool) && ProtonToolNames.Of(tool) is { } name ? $"Checking: {name}…"
            : Default;

    private static bool Reads(string tool)
        => tool.StartsWith("get_", StringComparison.Ordinal) || tool.StartsWith("list_", StringComparison.Ordinal)
            || tool.StartsWith("read_", StringComparison.Ordinal);
}
