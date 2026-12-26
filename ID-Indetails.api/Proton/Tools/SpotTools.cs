using System.ComponentModel;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>How the open tools describe a spot and a row to the model: one wording for open_page, open_record and show_spot.</summary>
internal static class SpotWords
{
    public const string Spot =
        "The part of the page to scroll to and light up, when the user wants to see something on it (\"show me the clients list\", " +
        "\"where are the overdue invoices?\"): one of the page's spots, as show_spot lists them. Leave out when they asked for the " +
        "page as a whole.";

    public const string Row =
        "With a spot that is a list (its entry says row_id): the one record to point at in it, by its id from find or a list tool. " +
        "If it isn't loaded on the page, the app opens the record instead.";

    public const string Figure =
        "With a spot that is a strip of figures (its entry lists them): the one figure to light up, such as profit. Leave out for the whole strip.";
}

/// <summary>What the open tools share about spots: a row read for this user, the command carrying the spot, and what is said back.</summary>
internal static class SpotRows
{
    /// <summary>
    /// The row asked for in a spot's list, read as open_record reads it (not found when the user can't see it), with
    /// the command that opens it instead when it isn't on the page. On a record's page, a row that belongs to another
    /// record (another project's requirement) is refused.
    /// </summary>
    public static async Task<(ProtonRef Record, ProtonRow Row)?> RowAsync(
        ProtonRecords records, ProtonSpotSpec? spot, long? rowId, ProtonRef? onRecord, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (rowId is not { } id)
        {
            return null;
        }

        if (spot?.Rows is not { } kind)
        {
            throw new ProtonToolInputException("row_id goes with a spot that is a list (its entry says row_id).");
        }

        var opened = await records.OpenAsync(kind, id, context, cancellationToken) ?? throw new Exceptions.Base.NotFoundException("Not found.");
        if (onRecord is not null && opened.Record.ParentId is { } parent && parent != onRecord.Id)
        {
            throw new ProtonToolInputException($"That {ProtonTargets.Records.GetValueOrDefault(kind)?.Noun ?? ProtonTargets.Name(kind)} isn't in {onRecord.Name}'s list.");
        }

        return (opened.Record, new ProtonRow(kind, opened.Record.Id, opened.Command));
    }

    /// <summary>A record's command with its spot, row and figure, named for the part it shows ("the requirements of Villa Mounir").</summary>
    public static ProtonUiCommand On(ProtonUiCommand command, ProtonSpot? name, ProtonSpotSpec? spot, ProtonRow? row, ProtonSpotFigure? figure, ProtonRef record)
        => spot is null ? command : command with { Spot = name, Row = row, Figure = figure, Label = $"{spot.Label} of {record.Name}" };

    /// <summary>What the model is told once a place opens, with the part it scrolls to and the days it opens on.</summary>
    public static string Note(ProtonSpotSpec? spot, (DateOnly From, DateOnly To)? days = null)
        => (spot is null ? "The app opens it" : $"The app opens it and scrolls to {spot.Label}") +
           (days is { } on ? $", on {on.From:yyyy-MM-dd} to {on.To:yyyy-MM-dd}," : "") +
           " when your answer is shown. Say what you opened in a few words.";
}

public sealed record ShowSpotInput
{
    [Description("The part to scroll to, on the page the user is on.")]
    public required ProtonSpot Spot { get; init; }

    [Description(SpotWords.Row)]
    public long? RowId { get; init; }

    [Description(SpotWords.Figure)]
    public ProtonSpotFigure? Figure { get; init; }
}

/// <summary>
/// Scrolls to a part of the page the user is on and lights it up (22 December 2026), without moving them: "where are
/// the overdue invoices?" on the Financials page. A part of another page opens there through open_page or open_record
/// with their spot, so it is checked as that page is. The part must be one this user sees.
/// </summary>
public sealed class ShowSpotTool(ProtonRecords records) : ProtonPlacesTool<ShowSpotInput>
{
    public const string ToolName = "show_spot";

    public override string Name => ToolName;

    public override string DescriptionFor(ProtonReach reach)
        => "Scroll to a part of the page the user is on and light it up for a moment, without leaving the page (\"show me the chart\", " +
           "\"where's the list?\" while they are on that page). To show a part of another page, open that page with open_page or " +
           "open_record and its spot instead: do that without being asked whenever you open a page to show something on it. The " +
           "spots this user sees, by page, with the words people use for them (and the tab, business, row_id or figure they take):" +
           ProtonSpots.Glossary(reach);

    public override bool OffersAny(ProtonReach reach) => reach.Spots.Count > 0;

    protected override void Narrow(JsonObject schema, ProtonReach reach)
        => schema.Keep("spot", Names(reach.Spots))
            .Drop("row_id", !reach.Spots.Any(s => ProtonSpots.All[s].Rows is not null))
            .Keep("figure", Names(reach.Spots.SelectMany(s => ProtonSpots.All[s].Figures).Distinct()));

    // anyone who uses Proton, service staff included: the part's own page and permission are checked below
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(ShowSpotInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var spec = ProtonSpots.All[input.Spot];
        var figure = ProtonSpots.Figure(spec, input.Figure);
        Here(input.Spot, spec, context);

        // the part's page as its own tool checks it
        var closed = spec.Page is { } page ? await ProtonPlaces.PageAsync(page, context) : await ProtonPlaces.RecordAsync(spec.Record!.Value, context);
        if (closed is not null)
        {
            throw closed.Refusal();
        }

        var at = context.Page;
        var onRecord = at is { EntityType: { } type, EntityId: { } id } && type == spec.Record
            ? await records.FindAsync(type, id, context, cancellationToken)
            : null;
        var domain = onRecord?.Domain ?? (at?.Area is DomainCodes.Design or DomainCodes.Execution ? at.Area : null);
        ProtonSpots.Check(spec, context.Access, domain);

        var row = await SpotRows.RowAsync(records, spec, input.RowId, onRecord, context, cancellationToken);
        var command = new ProtonUiCommand(ProtonUiCommandType.ShowSpot, spec.Label, Spot: input.Spot, Row: row?.Row, Figure: figure);
        return new ProtonToolOutput(
            new UiOutcome(spec.Label, "The app scrolls to it and lights it up when your answer is shown; the page stays. Say so in a few words."),
            row is { } shown ? [shown.Record] : []) { UiCommand = command };
    }

    /// <summary>
    /// The page the app says the user is on must be the spot's: a part of another page opens through its own tool,
    /// which checks that page. When the app didn't say, the app looks for the part itself and says when it isn't there.
    /// </summary>
    private static void Here(ProtonSpot spot, ProtonSpotSpec spec, ProtonToolContext context)
    {
        if (context.Page is not { } at)
        {
            return;
        }

        var name = ProtonSpots.Name(spot);
        // a record's own page (a person's, a lead's) is not its list's page, though the app names them alike
        if (spec.Page is { } page && (at.Page != page || (at.EntityType is { } shownKind && ProtonSpots.OfRecord(shownKind).Count > 0)))
        {
            throw new ProtonToolInputException($"The user isn't on the {ProtonTargets.Name(page)} page: open it with open_page and spot {name}.");
        }

        if (spec.Tab is { } tab && at.Tab is { } shownTab && shownTab != tab)
        {
            throw new ProtonToolInputException($"{name} is on the {ProtonTargets.Name(tab)} tab, and the user is on another: open it with open_page, tab {ProtonTargets.Name(tab)} and spot {name}.");
        }

        // the company overview's own cards are on its first tab; its other tabs open through open_surface
        if (spec.Page == ProtonPage.CompanyOverview && at.CompanyTab is not (null or ProtonCompanyTab.Overview))
        {
            throw new ProtonToolInputException($"{name} is on the company overview's first tab, and the user is on another: open it with open_page and spot {name}.");
        }

        if (spec.Record is { } kind && at.EntityType != kind)
        {
            throw new ProtonToolInputException($"The user isn't on a {ProtonTargets.Name(kind)}'s page: open one with open_record and spot {name}.");
        }

        if (spec.Section is { } section && at.Section is { } shown && shown != section)
        {
            throw new ProtonToolInputException($"{name} is on the {ProtonTargets.Name(section)} tab, and the user is on another: open it with open_record, section {ProtonTargets.Name(section)} and spot {name}.");
        }

        if (spec.Part is { } part && at.Part is { } shownPart && shownPart != part)
        {
            throw new ProtonToolInputException($"{name} is in the {ProtonTargets.Name(part)} part, and the user is on another: open it with open_record, part {ProtonTargets.Name(part)} and spot {name}.");
        }
    }
}
