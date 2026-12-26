using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.TimeOff;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Reports.Abstraction;
using ID_Indetails.api.Services.TimeOff.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record NotLoggingInput;

/// <param name="LoggedMinutes">Logged this week so far; null unless the user may see colleagues' hours.</param>
/// <param name="ExpectedMinutes">What there was to log this week so far, less excused days; null unless the user may see colleagues' hours.</param>
/// <param name="OffUntil">The last day of time off they have taken or are taking this week, if any.</param>
public sealed record NotLoggingRow(
    long Id,
    string Name,
    int? LoggedMinutes,
    int? ExpectedMinutes,
    int? OvertimeMinutes,
    bool RemindedToday,
    DateOnly? OffUntil);

/// <summary>
/// The Design employees who have logged no work this week, as GET /api/reports/not-logging returns them (report:view, Design
/// only), each with whether someone reminded them today and whether they are off this week. Hours only for those who
/// may see colleagues' hours; never pay.
/// </summary>
public sealed class GetNotLoggingTool(INotLoggingService notLogging, ITimeOffService timeOff) : ProtonReadTool<NotLoggingInput>
{
    public override string Name => "get_not_logging";

    public override string Description =>
        "The Design employees who have logged no work this week so far (the dashboard's \"not logging\"), each with " +
        "whether someone already reminded them today (one reminder a day, from anyone) and the last day of any time off " +
        "they are on this week; their hours this week only for users who may see colleagues' hours. Check it before " +
        "proposing a reminder.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.NotLogging));

    protected override ProtonShown ShownOf(NotLoggingInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.NotLogging));

    protected override async Task<ProtonToolOutput> RunAsync(NotLoggingInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var list = await notLogging.ListAsync(cancellationToken);
        var off = list.People.Count == 0
            ? []
            : (await timeOff.AwayAsync(new AwayQuery { From = list.WeekStart, To = list.Today }, cancellationToken))
                .GroupBy(a => a.UserId)
                .ToDictionary(g => g.Key, g => g.Max(a => a.LastDay));
        var rows = list.People.Select(p => new NotLoggingRow(
                p.Id, p.Name, p.LoggedMinutes, p.ExpectedMinutes, p.OvertimeMinutes, p.RemindedToday, off.TryGetValue(p.Id, out var until) ? until : null))
            .ToList();
        return new ProtonToolOutput(
            new { weekStart = list.WeekStart, today = list.Today, people = rows },
            rows.Select(r => new ProtonRef(ProtonRefType.Person, r.Id, r.Name, DomainCodes.Design)).ToList());
    }
}
