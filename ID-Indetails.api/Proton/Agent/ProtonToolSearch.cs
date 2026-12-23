namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// Past <c>Proton:DeferToolsAbove</c> tools, only these are sent in full; the rest are deferred and found through the
/// provider's tool search when a question needs them. The set is what most questions start with: finding a record,
/// the overviews and the analyses behind most "how is it going" questions, moving around the app and offering options.
/// </summary>
public static class ProtonToolSearch
{
    public static readonly IReadOnlySet<string> Core = new HashSet<string>(StringComparer.Ordinal)
    {
        "find", "get_attention", "list_projects", "get_project", "list_clients", "get_client", "get_person",
        "get_domain_dashboard", "get_recent_activity",
        "compare_work", "compare_money", "get_money_by_month", "summarize_changes", "review_project", "get_project_financials", "get_time_summary",
        "get_person_work", "list_work_entries",
        "open_record", "open_page", "open_surface", "offer_choices", "suggest_replies", "present_data", "add_up", "calculate", "refresh_page",
        // the part of the page the user is on: offered with the open tools, whose spots it describes
        "show_spot",
        // the user's yes or no to a waiting card, in their own words: acted on first, so never behind a search
        "confirm_action", "cancel_action",
        // Proton's own notes about the user, saved by its own judgment: it can't search for a tool it doesn't know it needs
        "save_to_memory", "forget_from_memory",
        // what it keeps track of for the user, started and closed by its own judgment of what they said
        "keep_follow_up", "change_follow_up", "close_follow_up", "list_follow_ups", "cancel_scheduled_change",
        // what a client paid or was invoiced in a period: read together with add_up, so offered with it
        "list_payments", "list_invoices",
        // one project's profitability and where it comes from; its simulator is found through search
        "get_project_financial_summary",
        // the company's cash ahead: any question about the future or an advice on spending starts from it
        "forecast_company_cash",
    };
}
