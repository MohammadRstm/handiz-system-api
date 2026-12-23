using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Company.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="Before">The types as proposed (<see cref="ProjectTypeText.Signature"/>): if any changed since, the change is refused.</param>
public sealed record ProjectTypeArgs(ProtonLabelStep Step, long? Id, string Before, ProjectTypeRequest? Name, ProjectTypeOrderRequest? Order);

public sealed record ProjectTypeInput : ProtonActionInput
{
    [Description("create, rename, archive (it can no longer be picked; projects that carry it keep it), restore, order (the pick list), or delete (only a type no project carries).")]
    public required ProtonLabelStep Step { get; init; }

    [Description("create: the new type's name. rename, archive, restore, delete: the existing type, by name.")]
    public string? Name { get; init; }

    [Description("rename: the new name.")]
    public string? NewName { get; init; }

    [Description("order: the types to put first, in this order, by name; the others follow in their present order.")]
    public IReadOnlyList<string>? First { get; init; }
}

/// <summary>
/// The company's project types (villa, apartment, ...), through the project-type endpoints once confirmed. Types are
/// found by name, as the account labels are. Renaming, archiving and deleting need the type's name typed on the card.
/// </summary>
public sealed class ProposeProjectTypeTool(IProjectTypeService types) : ProtonActionTool<ProjectTypeInput, ProjectTypeArgs>
{
    public override string Name => "propose_project_type";

    public override string Description =>
        "Propose a change to the company's project types (villa, apartment, interior, ...), which projects may carry: add " +
        "one, rename it, archive it (it can no longer be picked; projects that carry it keep it), restore it, reorder the " +
        "pick list, or delete one no project carries (a type in use is archived instead). Types are named, not numbered.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // add, rename, archive, restore, order and delete share one policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProjectTypesController>(nameof(ProjectTypesController.Create));

    protected override async Task<(ProjectTypeArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ProjectTypeInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var all = await types.ListAsync(true, cancellationToken);
        var before = ProjectTypeText.Signature(all);
        var active = all.Where(t => !t.Archived).OrderBy(t => t.Position).ToList();
        switch (input.Step)
        {
            case ProtonLabelStep.Create:
            {
                var name = SettingsText.Clean(input.Name ?? string.Empty) ?? throw new ProtonToolInputException("Give the new project type's name.");
                ProjectTypeText.RequireFree(all, name, null);
                return (new ProjectTypeArgs(input.Step, null, before, new ProjectTypeRequest { Name = name }, null),
                    new ProtonPreview($"Add the project type {name}", [new ProtonChange("Project type", null, name), new ProtonChange("Position", null, "last")],
                        "Projects can be given this type from then on.", Area: "company"),
                    null);
            }
            case ProtonLabelStep.Order:
            {
                var first = (input.First ?? []).Select(n => ProjectTypeText.Find(active, n)).DistinctBy(t => t.Id).ToList();
                if (first.Count == 0)
                {
                    throw new ProtonToolInputException("Name the project types to put first, in the order wanted.");
                }

                var order = first.Concat(active.Where(t => first.All(f => f.Id != t.Id))).ToList();
                if (order.Select(t => t.Id).SequenceEqual(active.Select(t => t.Id)))
                {
                    throw new ProtonToolInputException("The project types are already in that order.");
                }

                return (new ProjectTypeArgs(input.Step, null, before, null, new ProjectTypeOrderRequest { Ids = order.Select(t => t.Id).ToList() }),
                    new ProtonPreview("Reorder the project types",
                        [new ProtonChange("Pick list", string.Join(", ", active.Select(t => t.Name)), string.Join(", ", order.Select(t => t.Name)))],
                        "Archived types stay out of the list.", Area: "company"),
                    null);
            }
        }

        var type = ProjectTypeText.Find(all, input.Name ?? string.Empty);
        switch (input.Step)
        {
            case ProtonLabelStep.Rename:
            {
                var renamed = SettingsText.Clean(input.NewName ?? string.Empty) ?? throw new ProtonToolInputException("Give the new name.");
                if (renamed == type.Name)
                {
                    throw new ProtonToolInputException("The project type already has that name.");
                }

                ProjectTypeText.RequireFree(all, renamed, type.Id);
                return (new ProjectTypeArgs(input.Step, type.Id, before, new ProjectTypeRequest { Name = renamed }, null),
                    new ProtonPreview($"Rename the project type {type.Name}", [new ProtonChange("Name", type.Name, renamed)],
                        "Every project of this type shows the new name.",
                        Confirm: ProtonConfirm.Typed, Phrase: type.Name, Area: "company"),
                    null);
            }
            case ProtonLabelStep.Archive:
                if (type.Archived)
                {
                    throw new ProtonToolInputException($"{type.Name} is already archived.");
                }

                return (new ProjectTypeArgs(input.Step, type.Id, before, null, null),
                    new ProtonPreview($"Archive the project type {type.Name}", [new ProtonChange("State", "In use", "Archived")],
                        "It can no longer be picked for a project; projects that carry it keep it. It can be restored.",
                        Confirm: ProtonConfirm.Typed, Phrase: type.Name, Area: "company"),
                    null);
            case ProtonLabelStep.Delete:
                if (type.InUse)
                {
                    throw new ProtonToolInputException($"Projects carry {type.Name}, so it can't be deleted: archive it instead.");
                }

                return (new ProjectTypeArgs(input.Step, type.Id, before, null, null),
                    new ProtonPreview($"Delete the project type {type.Name}", [new ProtonChange("Project type", type.Name, "Deleted")],
                        "No project carries it. It is removed for good; a type with the same name can be added again later.",
                        Confirm: ProtonConfirm.Typed, Phrase: type.Name, Area: "company", Irreversible: true),
                    null);
            default:
                if (!type.Archived)
                {
                    throw new ProtonToolInputException($"{type.Name} isn't archived.");
                }

                return (new ProjectTypeArgs(input.Step, type.Id, before, null, null),
                    new ProtonPreview($"Restore the project type {type.Name}", [new ProtonChange("State", "Archived", "In use, last in the list")],
                        "It can be picked for projects again.", Area: "company"),
                    null);
        }
    }

    protected override object? RequestOf(ProjectTypeArgs args) => (object?)args.Name ?? args.Order;

    protected override async Task<ProtonActionDone> ExecuteAsync(ProjectTypeArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (ProjectTypeText.Signature(await types.ListAsync(true, cancellationToken)) != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The project types changed since Proton proposed this. Ask again.");
        }

        switch (args.Step)
        {
            case ProtonLabelStep.Create:
                var added = await types.AddAsync(args.Name!, cancellationToken);
                return new ProtonActionDone($"Added the project type {added.Name}.", "project_type", added.Id, []);
            case ProtonLabelStep.Rename:
                var renamed = await types.RenameAsync(args.Id!.Value, args.Name!, cancellationToken);
                return new ProtonActionDone($"Renamed the project type to {renamed.Name}.", "project_type", renamed.Id, []);
            case ProtonLabelStep.Archive:
                var archived = await types.ArchiveAsync(args.Id!.Value, cancellationToken);
                return new ProtonActionDone($"Archived the project type {archived.Name}.", "project_type", archived.Id, []);
            case ProtonLabelStep.Restore:
                var restored = await types.RestoreAsync(args.Id!.Value, cancellationToken);
                return new ProtonActionDone($"Restored the project type {restored.Name}.", "project_type", restored.Id, []);
            case ProtonLabelStep.Delete:
                await types.DeleteAsync(args.Id!.Value, cancellationToken);
                return new ProtonActionDone("Deleted the project type.", "project_type", args.Id.Value, []);
            default:
                await types.OrderAsync(args.Order!, cancellationToken);
                return new ProtonActionDone("Reordered the project types.", "project_type", 0, []);
        }
    }

    // the settings' project types section, where the list of types is kept
    protected override ProtonResultPlace PlaceOf(ProjectTypeArgs args, ProtonActionDone done)
        => ProtonResultPlace.InSettings(ProtonSettingsSection.Types);
}

internal static class ProjectTypeText
{
    /// <summary>The types and their order: if any of it differs at Confirm, a type changed since the card.</summary>
    public static string Signature(IEnumerable<ProjectTypeResponse> types)
        => string.Join(';', types.OrderBy(t => t.Id).Select(t => $"{t.Id}:{t.Name}:{t.Archived}:{t.Position}"));

    /// <summary>A type by name, whatever its case; the types that exist are named back when it isn't one.</summary>
    public static ProjectTypeResponse Find(IReadOnlyList<ProjectTypeResponse> types, string name)
        => types.FirstOrDefault(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
           ?? throw new ProtonToolInputException(
               $"There is no project type called \"{name.Trim()}\". The types: {string.Join(", ", types.OrderBy(t => t.Position).Select(t => t.Archived ? $"{t.Name} (archived)" : t.Name))}.");

    /// <summary>Names are unique whatever their case, archived types included.</summary>
    public static void RequireFree(IReadOnlyList<ProjectTypeResponse> types, string name, long? exceptId)
    {
        if (types.Any(t => t.Id != exceptId && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ProtonToolInputException($"There is already a project type called \"{name}\" (archived ones count too).");
        }
    }
}
