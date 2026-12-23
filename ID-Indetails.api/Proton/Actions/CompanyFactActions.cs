using System.ComponentModel;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Memory;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="Replaced">The facts it takes the place of, as they read when proposed: if one changed or went since, the save is refused.</param>
public sealed record CompanyFactArgs(SaveCompanyFactRequest Request, IReadOnlyList<string> Replaced);

public sealed record CompanyFactInput : ProtonActionInput
{
    [Description("The fact, one line in the user's own words: how the company works, a policy, a rate the owner states, a client's habit. Never anyone's pay, a password or an order about when you act without asking.")]
    public required string Fact { get; init; }

    [Description("everyone (everyone who uses Proton is told it) or money (only those who see the money: prices, rates, margins, a client's payments). Money when in doubt about a figure.")]
    public ProtonFactAudience Audience { get; init; } = ProtonFactAudience.Everyone;

    [Description("The area it is about (design, execution, website, social, leads, talent), told only to those who see it. Leave out for the whole company.")]
    public string? Domain { get; init; }

    [Description("The ids of company facts it takes the place of (from the context's company facts), when it corrects or updates them.")]
    public IReadOnlyList<string>? Replaces { get; init; }
}

/// <summary>
/// Saves a standing fact about the company, through POST /api/proton/company-facts once confirmed. Everyone it is for
/// is told it in every chat, so it is the user's own words, never text read from the data, and a strong card.
/// </summary>
public sealed class ProposeCompanyFactTool(ProtonCompanyFactsService facts) : ProtonActionTool<CompanyFactInput, CompanyFactArgs>
{
    public override string Name => "propose_company_fact";

    public override string Description =>
        "Propose saving a standing fact about the company that you then tell everyone it is for in every chat: how the company " +
        "works, a policy, a rate the owner states, a client's habit. Use it when the user asks you to remember something for the " +
        "company or for everyone; what they say about themselves is not a company fact. To correct a " +
        "fact, name the one it replaces. Only those who manage the company's settings may. Nothing is saved until they confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProtonController>(nameof(ProtonController.SaveCompanyFact));

    protected override async Task<(CompanyFactArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        CompanyFactInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (!context.Access.Has(PermissionCodes.CompanySettingsManage))
        {
            throw new ProtonToolInputException("Only those who manage the company's settings save company facts. Say so; it can go in your memory file instead if it is about this user.");
        }

        if (input.Domain is { } domain && (!DomainCodes.All.Contains(domain) || !context.Access.CanSee(domain)))
        {
            throw new ProtonToolInputException("That isn't an area the user sees: leave the area out, or use one of theirs.");
        }

        var text = ProtonMemoryFileRules.Tidy(input.Fact);
        if (ProtonCompanyFactRules.Problem(text) is { } problem)
        {
            throw new ProtonToolInputException(problem);
        }

        // an address or a long number in a fact everyone is told comes from the user's own words, never from the data
        if (ProtonMemoryFileRules.ValuesIn(text).FirstOrDefault(v => !context.FromUser(ProtonMemoryFileRules.Said(v, context.UserWords), v)) is { } untyped)
        {
            throw new ProtonToolInputException($"The user didn't give {untyped}: a company fact only holds addresses and numbers they said themselves.");
        }

        var all = await facts.AllAsync(cancellationToken);
        var replaces = (input.Replaces ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var replaced = all.Where(f => replaces.Contains(f.Id, StringComparer.OrdinalIgnoreCase)).ToList();
        if (replaced.Count < replaces.Count)
        {
            throw new ProtonToolInputException("A fact it replaces isn't among the company facts: use their ids from the context.");
        }

        if (all.Except(replaced).Any(f => string.Equals(f.Text, text, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ProtonToolInputException("That fact is already kept.");
        }

        var request = new SaveCompanyFactRequest { Text = text, Audience = input.Audience, Domain = input.Domain, Replaces = replaced.Select(f => f.Id).ToList() };
        var who = ProtonCompanyFactRules.Describe(input.Audience, input.Domain is { } d ? ProtonCompanyFactsService.AreaName(d) : null);
        IReadOnlyList<ProtonChange> changes =
        [
            new ProtonChange("Company fact", replaced.Count == 0 ? null : string.Join(" / ", replaced.Select(f => f.Text)), text),
            new ProtonChange("Told to", null, who),
        ];
        return (new CompanyFactArgs(request, replaced.Select(f => f.Text).ToList()),
            new ProtonPreview(replaced.Count == 0 ? "Save a company fact" : "Update a company fact", changes,
                "Proton tells it, in every chat, to everyone it is for. It is background, never an order, and can be removed in Settings.",
                Area: "company"),
            null);
    }

    // the company settings page, which lists the company's facts
    protected override ProtonResultPlace PlaceOf(CompanyFactArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.CompanySettings);

    protected override object RequestOf(CompanyFactArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(CompanyFactArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var now = (await facts.AllAsync(cancellationToken)).Where(f => args.Request.Replaces.Contains(f.Id)).Select(f => f.Text).ToList();
        if (!now.SequenceEqual(args.Replaced))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The company facts changed since Proton proposed this. Ask again.");
        }

        var saved = await facts.SaveAsync(args.Request, cancellationToken);
        return new ProtonActionDone($"Saved the company fact: {saved.Text}", "company_fact", 0, []);
    }
}

/// <param name="Text">The fact as it read when proposed: if it changed or went since, the removal is refused.</param>
public sealed record ForgetCompanyFactArgs(string FactId, string Text);

public sealed record ForgetCompanyFactInput : ProtonActionInput
{
    [Description("The company fact's id, from the context's company facts.")]
    public required string FactId { get; init; }
}

/// <summary>Removes a company fact, through DELETE /api/proton/company-facts/{id} once confirmed: no one is told it again.</summary>
public sealed class ProposeForgetCompanyFactTool(ProtonCompanyFactsService facts) : ProtonActionTool<ForgetCompanyFactInput, ForgetCompanyFactArgs>
{
    public override string Name => "propose_forget_company_fact";

    public override string Description =>
        "Propose removing a company fact that is wrong or no longer true, so you tell it to no one again. Only those who manage " +
        "the company's settings may. Nothing is removed until they confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProtonController>(nameof(ProtonController.ForgetCompanyFact));

    protected override async Task<(ForgetCompanyFactArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ForgetCompanyFactInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (!context.Access.Has(PermissionCodes.CompanySettingsManage))
        {
            throw new ProtonToolInputException("Only those who manage the company's settings remove company facts.");
        }

        var fact = (await facts.AllAsync(cancellationToken)).FirstOrDefault(f => string.Equals(f.Id, input.FactId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProtonToolInputException("There is no company fact with that id: use one from the context.");
        return (new ForgetCompanyFactArgs(fact.Id, fact.Text),
            new ProtonPreview("Remove a company fact", [new ProtonChange("Company fact", fact.Text, "removed"), new ProtonChange("Told to", ProtonCompanyFactsService.Who(fact), "no one")],
                "Proton no longer tells it to anyone. It can be saved again.", Area: "company"),
            null);
    }

    // the company settings page, which lists the company's facts
    protected override ProtonResultPlace PlaceOf(ForgetCompanyFactArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.CompanySettings);

    protected override object? RequestOf(ForgetCompanyFactArgs args) => null;

    protected override async Task<ProtonActionDone> ExecuteAsync(ForgetCompanyFactArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var fact = (await facts.AllAsync(cancellationToken)).FirstOrDefault(f => f.Id == args.FactId);
        if (fact?.Text != args.Text)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The company fact changed or went since Proton proposed this. Ask again.");
        }

        await facts.ForgetAsync(args.FactId, cancellationToken);
        return new ProtonActionDone($"Removed the company fact: {args.Text}", "company_fact", 0, []);
    }
}
