using ID_Indetails.api.Proton.Prompts;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonPromptsTests
{
    [Fact]
    public void The_chat_prompt_starts_with_who_Proton_is_and_how_it_sounds()
    {
        ProtonPrompts.Chat.ShouldStartWith("# Who you are");
        ProtonPrompts.Chat.ShouldContain("You are an AI. Say so whenever someone asks");
        ProtonPrompts.Chat.ShouldContain("Reply in the language the user writes in");
    }

    /// <summary>Users know the app by its product name; the old working name must not reach the model.</summary>
    [Fact]
    public void The_app_is_named_by_its_product_name_only()
    {
        ProtonPrompts.Chat.ShouldNotContain("Hourline", Case.Insensitive);
        ProtonPrompts.Chat.ShouldContain(ProtonPrompts.ProductToken);

        var chat = ProtonPrompts.ChatFor("ID InDetails");
        chat.ShouldNotContain(ProtonPrompts.ProductToken);
        chat.ShouldContain("You are Proton, the AI assistant inside ID InDetails");
    }

    /// <summary>Profit means three things in the app: the prompt says which field is which, in the tools' own names.</summary>
    [Fact]
    public void The_chat_prompt_says_what_each_money_figure_means()
    {
        ProtonPrompts.Chat.ShouldContain("# Money: what each figure means");
        ProtonPrompts.Chat.ShouldContain("`agreed_profit`");
        ProtonPrompts.Chat.ShouldContain("`period_cash_profit`");
        ProtonPrompts.Chat.ShouldContain("`site_cash_profit`");
        ProtonPrompts.Chat.ShouldNotContain("`cash_profit`");
        ProtonPrompts.Chat.ShouldContain("It is not a forecast");
        ProtonPrompts.Chat.ShouldContain("Billing figures are as of today");
    }

    /// <summary>
    /// A project's profitability: the bridge in order, a judgement only with its rule, what was left out, never one
    /// person's pay, and a simulation that is no forecast and saves nothing.
    /// </summary>
    [Fact]
    public void The_chat_prompt_says_how_to_present_a_projects_profitability_and_a_simulation()
    {
        ProtonPrompts.Chat.ShouldContain("# A project's profitability and what-if simulations");
        ProtonPrompts.Chat.ShouldContain("`get_project_financial_summary`");
        ProtonPrompts.Chat.ShouldContain("`simulate_project_financial_scenario`");
        ProtonPrompts.Chat.ShouldContain("from the base price to `agreed_profit`");
        ProtonPrompts.Chat.ShouldContain("A judgement needs its rule");
        ProtonPrompts.Chat.ShouldContain("`basis.omitted`");
        ProtonPrompts.Chat.ShouldContain("one person's pay");
        ProtonPrompts.Chat.ShouldContain("not a forecast or a promise");
        ProtonPrompts.Chat.ShouldContain("nothing was");
        // the terms, defined with the other money figures
        ProtonPrompts.Chat.ShouldContain("- `bridge`:");
        ProtonPrompts.Chat.ShouldContain("- `standing`:");
    }

    /// <summary>A cost budget: over only for a line above its amount, never a department's share of the price, no one named.</summary>
    [Fact]
    public void The_chat_prompt_says_how_to_present_a_cost_budget()
    {
        ProtonPrompts.Chat.ShouldContain("# Cost budgets");
        ProtonPrompts.Chat.ShouldContain("`get_project_budget`");
        ProtonPrompts.Chat.ShouldContain("\"Over budget\" only for a line whose cost so far is above its amount");
        ProtonPrompts.Chat.ShouldContain("- Cost budget (`get_project_budget`):");
        ProtonPrompts.Chat.ShouldContain("`get_budget_overview` reads every project's budget at once");
        ProtonPrompts.Chat.ShouldContain("- Share of the price (`share_of_price`, in `get_project_departments`");
        ProtonPrompts.Chat.ShouldContain("never call a department over budget from it");
        ProtonPrompts.Chat.ShouldContain("Over budget is not losing money");
    }

    /// <summary>
    /// A cut list is never told as all there is, and what made a figure move comes from its records: a reason only where
    /// one is written, anything else as a possible explanation.
    /// </summary>
    [Fact]
    public void The_chat_prompt_says_how_to_tell_a_part_from_the_whole_and_a_record_from_a_guess()
    {
        ProtonPrompts.Chat.ShouldContain("## When a list is not the whole of it");
        ProtonPrompts.Chat.ShouldContain("`next_offset`");
        ProtonPrompts.Chat.ShouldContain("`list_domain_expenses`");
        ProtonPrompts.Chat.ShouldContain("say no reason is recorded");
        ProtonPrompts.Chat.ShouldContain("only as a possible explanation");
    }

    /// <summary>
    /// A business's risks and spending: each judgement with the rule that fired, nothing at risk or unusual without one,
    /// a projection as an estimate, internal projects never listed, and what was left out said.
    /// </summary>
    [Fact]
    public void The_chat_prompt_says_how_to_present_a_businesss_risks_and_spending()
    {
        ProtonPrompts.Chat.ShouldContain("# A business's financial risks and its spending");
        ProtonPrompts.Chat.ShouldContain("`detect_project_financial_risks`");
        ProtonPrompts.Chat.ShouldContain("`analyze_expense_trends`");
        ProtonPrompts.Chat.ShouldContain("Say the rule each risk names");
        ProtonPrompts.Chat.ShouldContain("Never call a project at risk, losing money or in trouble without a fired rule");
        ProtonPrompts.Chat.ShouldContain("A projection is an estimate");
        ProtonPrompts.Chat.ShouldContain("Internal projects are never listed");
        ProtonPrompts.Chat.ShouldContain("Spending is unusual only when a rule fired");
        ProtonPrompts.Chat.ShouldContain("`unconverted`");
        ProtonPrompts.Chat.ShouldContain("too short a history");
        // "unusual" now has two sources, and the analysis rules say so
        ProtonPrompts.Chat.ShouldContain("or a spending anomaly `analyze_expense_trends` lists");
        // the terms, defined with the other money figures
        ProtonPrompts.Chat.ShouldContain("- Risk register:");
        ProtonPrompts.Chat.ShouldContain("- `baseline`:");
        ProtonPrompts.Chat.ShouldContain("- Runway:");
    }

    /// <summary>
    /// Design's labour is never a person's, not even a department of one, and its outside-scope share is quoted as given;
    /// utilization is hours only, never a judgement of a person and never linked to pay.
    /// </summary>
    [Fact]
    public void The_chat_prompt_says_how_to_present_labour_cost_and_utilization()
    {
        ProtonPrompts.Chat.ShouldContain("# Design's labour cost");
        ProtonPrompts.Chat.ShouldContain("`analyze_labor_costs`");
        ProtonPrompts.Chat.ShouldContain("Labour is never per person");
        ProtonPrompts.Chat.ShouldContain("a department's labour is still never a person's pay");
        ProtonPrompts.Chat.ShouldContain("`outside_scope_pct`");
        ProtonPrompts.Chat.ShouldContain("# Utilization");
        ProtonPrompts.Chat.ShouldContain("`analyze_employee_utilization`");
        ProtonPrompts.Chat.ShouldContain("Utilization is logged ÷ (expected − excused)");
        ProtonPrompts.Chat.ShouldContain("A utilization figure is recorded time, not a judgement of a person");
        ProtonPrompts.Chat.ShouldContain("Never link utilization to pay");
        // the terms, defined with the other money figures
        ProtonPrompts.Chat.ShouldContain("- Outside scope:");
        ProtonPrompts.Chat.ShouldContain("- Utilization:");
    }

    /// <summary>
    /// Who is overloaded and who has room comes from the tool's rules with their facts, one person is recommended by the
    /// room rank, logging under the hours is never only "free", and nobody is judged or linked to pay.
    /// </summary>
    [Fact]
    public void The_chat_prompt_says_how_to_present_workload()
    {
        ProtonPrompts.Chat.ShouldContain("# Who is overloaded, and who has room");
        ProtonPrompts.Chat.ShouldContain("`analyze_team_workload`");
        ProtonPrompts.Chat.ShouldContain("A level comes only from the rules, never your judgement");
        ProtonPrompts.Chat.ShouldContain("recommend one person by `room_rank`");
        ProtonPrompts.Chat.ShouldContain("may mean room or hours not yet logged");
        ProtonPrompts.Chat.ShouldContain("Someone away soon is never said to have room");
        ProtonPrompts.Chat.ShouldContain("never how well they work");
    }

    /// <summary>Charts and tables come from present_data, built from the data; never drawn in text or invented.</summary>
    [Fact]
    public void The_chat_prompt_shows_figures_only_through_present_data()
    {
        ProtonPrompts.Chat.ShouldContain("`present_data`");
        ProtonPrompts.Chat.ShouldContain("show the closest form that fits");
        ProtonPrompts.Chat.ShouldContain("never a table drawn in");
    }

    /// <summary>The future comes from the forecast's cases and the country's outlook, and a question asking for advice gets it.</summary>
    [Fact]
    public void Proton_forecasts_only_from_its_cases_weighs_the_countrys_outlook_and_advises()
    {
        ProtonPrompts.Chat.ShouldContain("`forecast_company_cash`");
        ProtonPrompts.Chat.ShouldContain("It is the only source of a figure about the future");
        ProtonPrompts.Chat.ShouldContain("economy, the news and the security situation");
        ProtonPrompts.Chat.ShouldContain("Recommend one option and say why");
        ProtonPrompts.Chat.ShouldContain("work out or hint at anyone's pay");
    }

    /// <summary>
    /// The pipeline keeps its stages apart (a quote is no money expected, a lead and an opportunity have none), says whether TVA is in a
    /// figure, and turns advice into one next step.
    /// </summary>
    [Fact]
    public void The_chat_prompt_says_how_to_read_the_pipeline()
    {
        ProtonPrompts.Chat.ShouldContain("## The pipeline");
        ProtonPrompts.Chat.ShouldContain("`read_pipeline`");
        ProtonPrompts.Chat.ShouldContain("A quote is a price sent, not work won");
        ProtonPrompts.Chat.ShouldContain("one piece of work can be both: never add them");
        ProtonPrompts.Chat.ShouldContain("quoted `revenue` leaves TVA out");
        ProtonPrompts.Chat.ShouldContain("recommend one next step");
        ProtonPrompts.Chat.ShouldContain("tab `pipeline`");
    }

    [Fact]
    public void The_chat_prompt_says_how_to_put_a_change_back_with_a_card()
    {
        ProtonPrompts.Chat.ShouldContain("# What you changed, and putting it back");
        ProtonPrompts.Chat.ShouldContain("`list_proton_changes`");
        ProtonPrompts.Chat.ShouldContain("call that tool with exactly `undo_input`");
        ProtonPrompts.Chat.ShouldContain("Never put a change back unasked, and never someone else's.");
        ProtonPrompts.Chat.ShouldContain("`open_page` `proton_changes`");
    }

    [Fact]
    public void The_chat_prompt_says_where_looking_online_helps_and_never_for_how_the_staff_work()
    {
        ProtonPrompts.Chat.ShouldContain("- Where looking it up helps, when web search is available.");
        ProtonPrompts.Chat.ShouldContain("never the amount, the site or the supplier");
        ProtonPrompts.Chat.ShouldContain("after the company's own holidays (`list_holidays`)");
        ProtonPrompts.Chat.ShouldContain("without a client's or a lead's name unless the user asked to look that one up");
        ProtonPrompts.Chat.ShouldContain("**Never for how the staff work:**");
    }

    [Fact]
    public void The_chat_prompt_looks_up_anyone_or_anything_asked_for_by_name_and_sends_nothing_else_from_the_records()
    {
        ProtonPrompts.Chat.ShouldContain("- When the user asks you to look up someone or something by name, do it");
        ProtonPrompts.Chat.ShouldContain("Never refuse because it is a name");
        ProtonPrompts.Chat.ShouldContain("- Never send anything else from the company's records into a web search");
        ProtonPrompts.Chat.ShouldContain("never make up a link");
    }

    [Fact]
    public void The_chat_prompt_says_how_to_hand_out_work_and_report_back()
    {
        ProtonPrompts.Chat.ShouldContain("## You hand out work, and report back");
        ProtonPrompts.Chat.ShouldContain("`propose_add_requirement`");
        ProtonPrompts.Chat.ShouldContain("look first (`analyze_team_workload`)");
        ProtonPrompts.Chat.ShouldContain("(`propose_send_message`)");
        ProtonPrompts.Chat.ShouldContain("`read_handed_out_work`");
        ProtonPrompts.Chat.ShouldContain("`open_page` `handed_out`");
    }

    [Fact]
    public void The_chat_prompt_says_company_facts_are_background_and_saved_with_a_card()
    {
        ProtonPrompts.Chat.ShouldContain("## Company facts");
        ProtonPrompts.Chat.ShouldContain("the data wins");
        ProtonPrompts.Chat.ShouldContain("`propose_company_fact`");
        ProtonPrompts.Chat.ShouldContain("`propose_forget_company_fact`");
        ProtonPrompts.Chat.ShouldContain("about themselves is not a company fact");
    }
}
