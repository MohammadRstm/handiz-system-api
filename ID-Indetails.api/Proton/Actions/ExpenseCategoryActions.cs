using System.ComponentModel;
using ID_Indetails.api.Business.Expenses;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Expenses;
using ID_Indetails.api.DTO.Response.Expenses;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Expenses.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="Step">add, rename, order or remove.</param>
/// <param name="Before">The business's categories (ids, in order) when proposed: if they changed since, the card no longer holds.</param>
public sealed record ExpenseCategoryArgs(
    string Step, string Domain, long? Id, AddExpenseCategoryRequest? Add, RenameExpenseCategoryRequest? Rename,
    OrderExpenseCategoriesRequest? Order, IReadOnlyList<long> Before, IReadOnlyList<string> BeforeNames);

public sealed record ExpenseCategoryInput : ProtonActionInput
{
    [Description("design or execution: the business whose expense categories change.")]
    public required string Domain { get; init; }

    [Description("add, rename, order or remove.")]
    public required string Step { get; init; }

    [Description("rename and remove: the category, by its name or code.")]
    public string? Category { get; init; }

    [Description("add and rename: the new name, as the user said it.")]
    public string? Name { get; init; }

    [Description("order: every one of the business's categories, by name or code, in the new order.")]
    public IReadOnlyList<string>? Order { get; init; }
}

/// <summary>
/// Changes a business's expense categories once confirmed (POST, PUT and DELETE /api/expense-categories): adds one,
/// renames one (its expenses keep it; only its name changes), puts them in a new order, or removes one nothing uses.
/// "Other" is every business's fallback and is only renamed. They take <c>financial:write</c>.
/// </summary>
public sealed class ProposeExpenseCategoryTool(IExpenseCategoryService categories)
    : ProtonActionTool<ExpenseCategoryInput, ExpenseCategoryArgs>
{
    private const string Add = "add";
    private const string Rename = "rename";
    private const string Order = "order";
    private const string Remove = "remove";

    private static readonly ProtonEndpoint RenameEndpoint = ProtonEndpoint.OfWrite<ExpenseCategoriesController>(nameof(ExpenseCategoriesController.Rename));
    private static readonly ProtonEndpoint OrderEndpoint = ProtonEndpoint.OfWrite<ExpenseCategoriesController>(nameof(ExpenseCategoriesController.Order));
    private static readonly ProtonEndpoint RemoveEndpoint = ProtonEndpoint.OfWrite<ExpenseCategoriesController>(nameof(ExpenseCategoriesController.Remove));

    public override string Name => "propose_expense_category";

    public override string Description =>
        "Propose changing a business's (Design's or Execution's) expense categories: add one, rename one (its expenses " +
        "keep it), put them all in a new order, or remove one no expense or budget line uses. \"Other\" is the fallback: " +
        "it is renamed, never removed.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ExpenseCategoriesController>(nameof(ExpenseCategoriesController.Add));

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints => [Endpoint, RenameEndpoint, OrderEndpoint, RemoveEndpoint];

    protected override ProtonEndpoint? StepOf(ExpenseCategoryArgs args) => args.Step switch
    {
        Rename => RenameEndpoint,
        Order => OrderEndpoint,
        Remove => RemoveEndpoint,
        _ => Endpoint,
    };

    protected override async Task<(ExpenseCategoryArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ExpenseCategoryInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var domain = input.Domain.Trim().ToLowerInvariant();
        if (ExpenseCategoryRules.CheckDomain(domain) is { } noCategories)
        {
            throw new ProtonToolInputException(noCategories.Message);
        }

        var step = input.Step.Trim().ToLowerInvariant();
        var list = await categories.ListAsync(domain, cancellationToken);
        var business = domain == DomainCodes.Design ? "Design" : "Execution";
        var before = list.Select(c => c.Id).ToList();
        var beforeNames = list.Select(c => c.Name).ToList();
        var all = string.Join(", ", beforeNames);
        switch (step)
        {
            case Add:
            {
                var name = Named(input.Name, list.Select(c => c.Name));
                return (new ExpenseCategoryArgs(Add, domain, null, new AddExpenseCategoryRequest(domain, name), null, null, before, beforeNames),
                    new ProtonPreview($"Add the expense category {name} to {business}",
                        [new ProtonChange("Categories", all, string.Join(", ", beforeNames.Append(name)))],
                        "It can be removed again while nothing uses it."),
                    null);
            }
            case Rename:
            {
                var category = Find(list, input.Category);
                var name = Named(input.Name, list.Where(c => c.Id != category.Id).Select(c => c.Name));
                return (new ExpenseCategoryArgs(Rename, domain, category.Id, null, new RenameExpenseCategoryRequest(name), null, before, beforeNames),
                    new ProtonPreview($"Rename {business}'s expense category {category.Name}", [new ProtonChange("Name", category.Name, name)],
                        "Its expenses keep it: only its name changes."),
                    null);
            }
            case Order:
            {
                var wanted = (input.Order ?? []).Select(n => Find(list, n)).ToList();
                if (wanted.Count != list.Count || wanted.Select(c => c.Id).Distinct().Count() != list.Count)
                {
                    throw new ProtonToolInputException($"Give every one of {business}'s categories once, in the new order: {all}.");
                }

                var after = wanted.Select(c => c.Id).ToList();
                if (after.SequenceEqual(before))
                {
                    throw new ProtonToolInputException("They are in that order already.");
                }

                return (new ExpenseCategoryArgs(Order, domain, null, null, null, new OrderExpenseCategoriesRequest(domain, after), before, beforeNames),
                    new ProtonPreview($"Reorder {business}'s expense categories",
                        [new ProtonChange("Order", all, string.Join(", ", wanted.Select(c => c.Name)))]),
                    null);
            }
            case Remove:
            {
                var category = Find(list, input.Category);
                if (category.Code == ExpenseCategoryRules.Other)
                {
                    throw new ProtonToolInputException(ExpenseCategoryRules.CheckRemovable(category.Code, 0)!.Message);
                }

                if (category.Removable == false)
                {
                    throw new ProtonToolInputException($"{category.Name} is used by expenses or budget lines, so it can't be removed: rename it instead.");
                }

                return (new ExpenseCategoryArgs(Remove, domain, category.Id, null, null, null, before, beforeNames),
                    new ProtonPreview($"Remove {business}'s expense category {category.Name}",
                        [new ProtonChange("Categories", all, string.Join(", ", beforeNames.Where(n => n != category.Name)))],
                        "Nothing uses it. It can be added again, but not undone.",
                        Confirm: ProtonConfirm.Typed, Phrase: category.Name, Irreversible: true),
                    null);
            }
            default:
                throw new ProtonToolInputException("The step is add, rename, order or remove.");
        }
    }

    /// <summary>A new name held to the service's rule: not empty, short enough, and no other category's.</summary>
    private static string Named(string? name, IEnumerable<string> others)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ProtonToolInputException("Give the name the user wants.");
        }

        return ExpenseCategoryRules.CheckName(name, others) is { } denial ? throw new ProtonToolInputException(denial.Message) : name.Trim();
    }

    private static ExpenseCategoryResponse Find(IReadOnlyList<ExpenseCategoryResponse> list, string? named)
    {
        var wanted = named?.Trim() ?? string.Empty;
        return list.FirstOrDefault(c => string.Equals(c.Code, wanted, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProtonToolInputException($"There is no expense category called {wanted}. They are: {string.Join(", ", list.Select(c => c.Name))}.");
    }

    // the business's Finance settings, which list its expense categories
    protected override ProtonResultPlace PlaceOf(ExpenseCategoryArgs args, ProtonActionDone done)
        => ProtonResultPlace.InSettings(ProtonSettingsSection.Finance, args.Domain);

    protected override object? RequestOf(ExpenseCategoryArgs args) => (object?)args.Add ?? (object?)args.Rename ?? args.Order;

    protected override async Task<ProtonActionDone> ExecuteAsync(ExpenseCategoryArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var list = await categories.ListAsync(args.Domain, cancellationToken);
        if (!list.Select(c => c.Id).SequenceEqual(args.Before) || !list.Select(c => c.Name).SequenceEqual(args.BeforeNames))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The expense categories changed since Proton proposed this. Ask again.");
        }

        switch (args.Step)
        {
            case Add:
                var added = await categories.AddAsync(args.Add!, cancellationToken);
                return new ProtonActionDone($"Added the expense category {added.Name}.", "expense_category", added.Id, []);
            case Rename:
                var renamed = await categories.RenameAsync(args.Id!.Value, args.Rename!, cancellationToken);
                return new ProtonActionDone($"Renamed the expense category to {renamed.Name}.", "expense_category", renamed.Id, []);
            case Order:
                var ordered = await categories.OrderAsync(args.Order!, cancellationToken);
                return new ProtonActionDone("Put the expense categories in their new order.", "expense_category", ordered[0].Id, []);
            default:
                await categories.RemoveAsync(args.Id!.Value, cancellationToken);
                return new ProtonActionDone("Removed the expense category.", "expense_category", args.Id.Value, []);
        }
    }
}
