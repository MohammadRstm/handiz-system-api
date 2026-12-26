namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// What a tool is called on screen, so the chat can show which ones Proton used without showing their code names. A
/// tool with no name of its own here takes one from its code name ("list_work_entries" is "Work entries"), so a new
/// tool reads properly from the start. Like the status phrases, a name never carries the tool's input or data.
/// </summary>
public static class ProtonToolNames
{
    /// <summary>The provider's own tools (Proton:Web), which run inside a model call.</summary>
    public const string WebSearch = "web_search", WebFetch = "web_fetch";

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        [WebSearch] = "Web search",
        [WebFetch] = "Web pages",
        ["find"] = "Search",
        ["find_recipient"] = "Contacts",
        ["calculate"] = "Calculator",
        ["add_up"] = "Calculator",
        ["present_data"] = "Charts and tables",
        ["get_my_permissions"] = "Your access",
        ["get_attention"] = "Needs attention",
        ["get_money_attention"] = "Money needing attention",
        ["summarize_changes"] = "What changed",
        ["compare_work"] = "Hours compared",
        ["compare_money"] = "Figures compared",
        ["analyze_hours"] = "Hours",
        ["find_unusual_hours"] = "Unusual hours",
        ["forecast_team_capacity"] = "Capacity ahead",
        ["analyze_money"] = "Money over time",
        ["compare_projects"] = "Projects compared",
        ["simulate_business_scenario"] = "What-if scenario",
        ["review_project"] = "Project review",
        ["get_project_financials"] = "Project money",
        ["get_project_financial_summary"] = "Project profit",
        ["get_project_boa"] = "BOA",
        ["get_finance_projects"] = "Projects and money",
        ["get_money_by_month"] = "Money by month",
        ["detect_project_financial_risks"] = "Financial risks",
        ["get_budget_overview"] = "Project budgets",
        ["list_domain_expenses"] = "Expenses",
        ["simulate_project_financial_scenario"] = "What-if scenario",
        ["forecast_company_cash"] = "Cash forecast",
        ["analyze_labor_costs"] = "Labour costs",
        ["get_person"] = "Profile",
        ["get_person_work"] = "Hours",
        ["get_person_overtime"] = "Overtime",
        ["get_not_logging"] = "Who isn't logging",
        ["who_is_away"] = "Who's away",
        ["read_handed_out_work"] = "Handed-out work",
        ["list_proton_changes"] = "Proton's changes",
        ["list_proton_actions"] = "Proton's cards",
        ["list_follow_ups"] = "Follow-ups",
        ["keep_follow_up"] = "Follow-ups",
        ["change_follow_up"] = "Follow-ups",
        ["close_follow_up"] = "Follow-ups",
        ["cancel_scheduled_change"] = "Scheduled changes",
        ["save_to_memory"] = "Memory",
        ["forget_from_memory"] = "Memory",
        ["set_preference"] = "Preferences",
        ["confirm_action"] = "Your card",
        ["cancel_action"] = "Your card",
        ["open_page"] = "Opening pages",
        ["open_record"] = "Opening pages",
        ["open_surface"] = "Opening pages",
        ["refresh_page"] = "Opening pages",
        ["show_spot"] = "Opening pages",
        ["fill_form"] = "Filling in a form",
        ["make_social_media"] = "Pictures and videos",
        ["suggest_social_boosts"] = "Boost ideas",
    };

    /// <summary>Only add buttons under the answer, or the page behind it: nothing was looked up, so nothing is named.</summary>
    private static readonly HashSet<string> Unnamed = new(StringComparer.Ordinal) { "suggest_replies", "offer_choices", "show_evidence" };

    private static readonly string[] Verbs = ["get_", "list_", "read_", "analyze_", "look_at_"];

    private static readonly Dictionary<string, string> Spelled = new(StringComparer.Ordinal)
    {
        ["boq"] = "BOQ", ["boqs"] = "BOQs", ["vo"] = "VO", ["vos"] = "VOs", ["proton"] = "Proton", ["higgsfield"] = "Higgsfield",
    };

    /// <summary>The tool's name on screen; null for one that isn't shown.</summary>
    public static string? Of(string tool)
    {
        if (Unnamed.Contains(tool))
        {
            return null;
        }

        if (Names.TryGetValue(tool, out var name))
        {
            return name;
        }

        // a proposal changes nothing until its card gets a yes, so it is named as the card, never as the change done
        if (tool.StartsWith("propose_", StringComparison.Ordinal))
        {
            return $"Card: {Words(tool["propose_".Length..])}";
        }

        var verb = Verbs.FirstOrDefault(v => tool.StartsWith(v, StringComparison.Ordinal));
        var words = Words(verb is null ? tool : tool[verb.Length..]);
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>The change a tool makes, in plain words, when it was never begun and so has no title of its own.</summary>
    public static string Change(string tool)
        => tool.StartsWith("propose_", StringComparison.Ordinal) ? Words(tool["propose_".Length..]) : "your answer to a card";

    private static string Words(string code)
        => string.Join(' ', code.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => Spelled.GetValueOrDefault(w, w)));
}
