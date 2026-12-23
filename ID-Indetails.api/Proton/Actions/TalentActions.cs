using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.Talent;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Talent;
using ID_Indetails.api.DTO.Response.Talent;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Geocoding.Abstraction;
using ID_Indetails.api.Services.Talent.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/*
 * The Talent area's job openings: writing one, changing it, putting it on the public careers page and taking it off
 * (in the Website family: the careers page is the public website's), and deleting one nobody applied to (Deletes).
 * Nothing here touches a person who applied: moving, noting, adding or deleting applicants stays on the Talent pages.
 * A job's pay range never reaches Proton: it isn't read, shown or stored with a proposal, and a change keeps the one
 * the job has when it is made, read again from the database then.
 */

public enum ProtonJobStep
{
    Create,
    Update,
    Open,
    Close,
}

/// <summary>A job's wording and terms as Proton sets them: every field of the form but its pay range.</summary>
public sealed record JobText(
    string Title, string City, string Country, JobWorkplace Workplace, JobContractType ContractType, string Description,
    JobPortfolioRule Portfolio, DateOnly? ClosesOn, IReadOnlyList<JobRequirementRequest> Requirements);

/// <param name="Before">The job's last change when proposed (and its status): if either changed since, the step is refused.</param>
public sealed record JobArgs(ProtonJobStep Step, long? JobId, JobText? Text, DateTime? Before, JobPositionStatus? StatusBefore);

public sealed record JobRequirementInput
{
    [Description("One line, 3 to 300 characters: what the person must know or be able to do.")]
    public required string Text { get; init; }

    [Description("true for a must-have (a job opens only with at least one), false for a nice-to-have.")]
    public required bool MustHave { get; init; }
}

public sealed record JobInput : ProtonActionInput
{
    [Description("create a new job (a draft nobody sees), update one, open one (it goes on the public careers page) or close one (it leaves it).")]
    public required ProtonJobStep Step { get; init; }

    [Description("The job's id, from get_job_openings; for update, open and close.")]
    public long? JobId { get; init; }

    [Description("The job's title, one line. For create, required; for update, only to change it.")]
    public string? Title { get; init; }

    [Description("The city it is in. For create, required.")]
    public string? City { get; init; }

    [Description("The country, by name or code (LB). For create, required.")]
    public string? Country { get; init; }

    [Description("on_site, hybrid or remote. For create, required.")]
    public JobWorkplace? Workplace { get; init; }

    [Description("full_time, part_time, contract or internship. For create, required.")]
    public JobContractType? ContractType { get; init; }

    [Description("The job's description, plain text, 20 to 8,000 characters: the user's words, or written from what they asked. " +
                 "It is shown whole on the card. For create, required.")]
    public string? Description { get; init; }

    [Description("The requirements, in order: the whole list, which replaces the job's (up to 30). They may not ask about age, " +
                 "gender, marital status, religion, nationality, appearance, health or a photo.")]
    public IReadOnlyList<JobRequirementInput>? Requirements { get; init; }

    [Description("Whether the form asks for a link to a portfolio: not_asked (the default for a new job), optional or required.")]
    public JobPortfolioRule? Portfolio { get; init; }

    [Description("The last day it takes applications (yyyy-MM-dd). Leave out for none on a new job, or to keep it on a change.")]
    public DateOnly? ClosesOn { get; init; }

    [Description("update: true to take the closing day away, so the job stays open until someone closes it.")]
    public bool? NoClosingDay { get; init; }
}

/// <summary>
/// Writes, changes, opens or closes one of the Talent area's job openings, through its endpoints once confirmed with the
/// job's title shown on the card to check. The job's pay range and who is hiring stay as they are.
/// </summary>
public sealed class ProposeJobTool(ITalentJobService jobs, IPlaceDirectory places) : ProtonActionTool<JobInput, JobArgs>
{
    public const string ToolName = "propose_job";

    public override string Name => ToolName;

    public override string Description =>
        "Propose writing a new job opening in the Talent area (saved as a draft nobody sees), changing one, opening one onto " +
        "the public careers page (anyone can then apply), or closing one (it leaves the careers page; its applications stay). " +
        "The description and requirements are the user's words or written from what they asked, and the card shows them " +
        "whole. Read the job with get_job_opening before changing it. The pay range and who is hiring are set on the job's " +
        "page, never here; nothing here touches anyone who applied. Deleting a job is propose_delete_job. The user checks " +
        "the job's title on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override string? OnlyInDomain => DomainCodes.Talent;

    private static readonly IReadOnlyDictionary<ProtonJobStep, ProtonEndpoint> Steps = new Dictionary<ProtonJobStep, ProtonEndpoint>
    {
        [ProtonJobStep.Create] = ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.CreateJob)),
        [ProtonJobStep.Update] = ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.UpdateJob)),
        [ProtonJobStep.Open] = ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.OpenJob)),
        [ProtonJobStep.Close] = ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.CloseJob)),
    };

    public override ProtonEndpoint Endpoint => Steps[ProtonJobStep.Update];

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints { get; } = Steps.Values.ToList();

    protected override ProtonEndpoint StepOf(JobArgs args) => Steps[args.Step];

    protected override async Task<(JobArgs, ProtonPreview, ProtonRef?)> ProposeAsync(JobInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Step == ProtonJobStep.Create)
        {
            var text = new JobText(
                Required(input.Title, "the job's title"), Required(input.City, "the city"), Required(input.Country, "the country"),
                input.Workplace ?? throw new ProtonToolInputException("Where is the work done: on_site, hybrid or remote?"),
                input.ContractType ?? throw new ProtonToolInputException("Which contract: full_time, part_time, contract or internship?"),
                Required(input.Description, "the job's description"), input.Portfolio ?? JobPortfolioRule.NotAsked, input.ClosesOn,
                Requirements(input.Requirements) ?? []);
            text = Checked(text, context.Today);
            return (new JobArgs(input.Step, null, text, null, null),
                new ProtonPreview($"Write the job {text.Title}", JobWords.Lines(null, text),
                    "It is saved as a draft: nobody sees it until it is opened onto the careers page. You are the one hiring for it.",
                    Confirm: ProtonConfirm.Typed, Phrase: text.Title, Area: DomainCodes.Talent),
                null);
        }

        var job = await jobs.GetAsync(input.JobId ?? throw new ProtonToolInputException("Which job? Give its id, from get_job_openings."), cancellationToken);
        var s = job.Summary;
        var stamp = job.UpdatedAt ?? job.CreatedAt;
        if (input.Step == ProtonJobStep.Open)
        {
            if (s.TakingApplications)
            {
                throw new ProtonToolInputException($"{s.Title} is already on the careers page.");
            }

            TalentRules.CheckCanOpen(job.Requirements.Count(r => r.MustHave), s.ClosesOn, context.Today).ThrowIfDenied();
            return (new JobArgs(input.Step, s.Id, null, stamp, s.Status),
                new ProtonPreview($"Open {s.Title} on the careers page", [new ProtonChange("Job", SocialWords.Of(s.Status), "open, on the careers page")],
                    $"It shows on the company's public careers page as soon as you confirm, and anyone can apply {(s.ClosesOn is { } last ? $"until {last:yyyy-MM-dd}" : "until it is closed")}.",
                    Confirm: ProtonConfirm.Typed, Phrase: s.Title, Area: DomainCodes.Talent),
                null);
        }

        if (input.Step == ProtonJobStep.Close)
        {
            if (s.Status != JobPositionStatus.Open)
            {
                throw new ProtonToolInputException($"{s.Title} isn't open, so there is nothing to close.");
            }

            return (new JobArgs(input.Step, s.Id, null, stamp, s.Status),
                new ProtonPreview($"Close {s.Title}", [new ProtonChange("Job", "open, on the careers page", "closed")],
                    "It leaves the careers page as soon as you confirm, and no one else can apply. The applications it has are kept.",
                    Confirm: ProtonConfirm.Typed, Phrase: s.Title, Area: DomainCodes.Talent),
                null);
        }

        var before = JobWords.TextOf(job);
        var after = before with
        {
            Title = input.Title?.Trim() ?? before.Title,
            City = input.City?.Trim() ?? before.City,
            Country = input.Country?.Trim() ?? before.Country,
            Workplace = input.Workplace ?? before.Workplace,
            ContractType = input.ContractType ?? before.ContractType,
            Description = input.Description?.Trim() ?? before.Description,
            Portfolio = input.Portfolio ?? before.Portfolio,
            ClosesOn = input.NoClosingDay == true ? null : input.ClosesOn ?? before.ClosesOn,
            Requirements = Requirements(input.Requirements) ?? before.Requirements,
        };
        after = Checked(after, context.Today);
        var lines = JobWords.Lines(before, after);
        if (lines.Count == 0)
        {
            throw new ProtonToolInputException("That changes nothing: say what to change.");
        }

        return (new JobArgs(input.Step, s.Id, after, stamp, s.Status),
            new ProtonPreview($"Change the job {s.Title}", lines,
                s.TakingApplications ? "It is on the careers page: the change shows there as soon as you confirm." : "It isn't on the careers page: nobody outside sees the change.",
                Confirm: ProtonConfirm.Typed, Phrase: s.Title, Area: DomainCodes.Talent),
            null);
    }

    /// <summary>The form's request without a pay range: what is validated on the card and again on confirming.</summary>
    protected override object? RequestOf(JobArgs args) => args.Text is { } text ? JobWords.RequestOf(text, null) : null;

    // the job's own page on the jobs list, where its words and its place on the careers page show
    protected override ProtonResultPlace PlaceOf(JobArgs args, ProtonActionDone done)
        => new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.TalentJobs, JobId = done.ResultId });

    protected override async Task<ProtonActionDone> ExecuteAsync(JobArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.Step == ProtonJobStep.Create)
        {
            var created = await jobs.CreateAsync(JobWords.RequestOf(args.Text!, null), cancellationToken);
            return new ProtonActionDone($"Wrote the job {created.Summary.Title} as a draft.", "job", created.Summary.Id, []);
        }

        var job = await jobs.GetAsync(args.JobId!.Value, cancellationToken);
        if ((job.UpdatedAt ?? job.CreatedAt) != args.Before || job.Summary.Status != args.StatusBefore)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The job changed since Proton proposed this. Ask again.");
        }

        switch (args.Step)
        {
            case ProtonJobStep.Open:
                var opened = await jobs.OpenAsync(job.Summary.Id, cancellationToken);
                return new ProtonActionDone($"{opened.Summary.Title} is on the careers page.", "job", opened.Summary.Id, []);
            case ProtonJobStep.Close:
                var closed = await jobs.CloseAsync(job.Summary.Id, cancellationToken);
                return new ProtonActionDone($"Closed {closed.Summary.Title}: it left the careers page.", "job", closed.Summary.Id, []);
            default:
                // the pay range is the job's own, read now: it never went through the proposal
                var request = JobWords.RequestOf(args.Text!, job);
                await context.ValidateAsync(request, cancellationToken);
                var updated = await jobs.UpdateAsync(job.Summary.Id, request, cancellationToken);
                return new ProtonActionDone($"Changed the job {updated.Summary.Title}.", "job", updated.Summary.Id, []);
        }
    }

    /// <summary>
    /// The service's own checks that need no writing (a country of the list, fair wording, a closing day not passed),
    /// with the country named as the job will keep it.
    /// </summary>
    private JobText Checked(JobText text, DateOnly today)
    {
        var country = places.Country(text.Country)
            ?? throw new ProtonToolInputException($"“{text.Country}” isn't a country of the list: give its name or its two-letter code.");
        TalentRules.CheckFair(text.Title, text.Requirements.Select(r => r.Text)).ThrowIfDenied();
        if (text.ClosesOn < today)
        {
            throw new ProtonToolInputException("The closing day has passed: choose today or a later day, or none.");
        }

        return text with { Country = country.Name };
    }

    private static string Required(string? value, string what)
        => string.IsNullOrWhiteSpace(value) ? throw new ProtonToolInputException($"Give {what}.") : value.Trim();

    private static IReadOnlyList<JobRequirementRequest>? Requirements(IReadOnlyList<JobRequirementInput>? given)
        => given?.Select(r => new JobRequirementRequest { Text = r.Text.Trim(), MustHave = r.MustHave }).ToList();
}

public sealed record DeleteJobArgs(long JobId, DateTime Before);

public sealed record DeleteJobInput : ProtonActionInput
{
    [Description("The job's id, from get_job_openings.")]
    public required long JobId { get; init; }
}

/// <summary>Deletes a job opening nobody applied to, once confirmed with its title shown on the card to check. One with applications is closed instead.</summary>
public sealed class ProposeDeleteJobTool(ITalentJobService jobs) : ProtonActionTool<DeleteJobInput, DeleteJobArgs>
{
    public override string Name => "propose_delete_job";

    public override string Description =>
        "Propose deleting one of the Talent area's job openings, for good. Only a job nobody applied to: one with applications " +
        "is closed instead (propose_job with close), and its applications are kept. The user checks the job's title on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override string? OnlyInDomain => DomainCodes.Talent;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.DeleteJob));

    protected override async Task<(DeleteJobArgs, ProtonPreview, ProtonRef?)> ProposeAsync(DeleteJobInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var job = await jobs.GetAsync(input.JobId, cancellationToken);
        var s = job.Summary;
        if (s.Applications > 0)
        {
            throw new ProtonToolInputException(
                $"{s.Applications.ToString(CultureInfo.InvariantCulture)} people applied to {s.Title}, so it can only be closed (propose_job with close): their applications are kept for their time.");
        }

        return (new DeleteJobArgs(s.Id, job.UpdatedAt ?? job.CreatedAt),
            new ProtonPreview($"Delete the job {s.Title}", [new ProtonChange("Job", $"{s.Title} ({SocialWords.Of(s.Status)})", "deleted")],
                s.TakingApplications ? "It leaves the careers page and is deleted for good." : "It is deleted for good.",
                Confirm: ProtonConfirm.Typed, Phrase: s.Title, Area: DomainCodes.Talent, Irreversible: true),
            null);
    }

    protected override object? RequestOf(DeleteJobArgs args) => null;

    // the jobs list it was removed from
    protected override ProtonResultPlace PlaceOf(DeleteJobArgs args, ProtonActionDone done) => ProtonResultPlace.OnPage(ProtonPage.TalentJobs);

    protected override async Task<ProtonActionDone> ExecuteAsync(DeleteJobArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var job = await jobs.GetAsync(args.JobId, cancellationToken);
        if ((job.UpdatedAt ?? job.CreatedAt) != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The job changed since Proton proposed this. Ask again.");
        }

        // the service refuses it if someone applied since the card
        await jobs.DeleteAsync(job.Summary.Id, cancellationToken);
        return new ProtonActionDone($"Deleted the job {job.Summary.Title}.", "job", job.Summary.Id, []);
    }
}

internal static class JobWords
{
    public static JobText TextOf(JobPositionResponse job) => new(
        job.Summary.Title, job.Summary.City, job.Summary.Country, job.Summary.Workplace, job.Summary.ContractType, job.Description, job.Portfolio,
        job.Summary.ClosesOn, job.Requirements.Select(r => new JobRequirementRequest { Text = r.Text, MustHave = r.MustHave }).ToList());

    /// <summary>
    /// The form's request: Proton's text, with the pay range <paramref name="current"/> has (none for a new job) and its
    /// owner kept (the service keeps them when none is sent).
    /// </summary>
    public static JobPositionRequest RequestOf(JobText text, JobPositionResponse? current) => new()
    {
        Title = text.Title, City = text.City, Country = text.Country, Workplace = text.Workplace, ContractType = text.ContractType,
        Description = text.Description, Portfolio = text.Portfolio, ClosesOn = text.ClosesOn, Requirements = text.Requirements,
        PayMin = current?.PayMin, PayMax = current?.PayMax, PayCurrency = current?.PayCurrency, PayShown = current?.PayShown ?? false,
    };

    /// <summary>The card's lines: every field of a new job, only what differs on a change; the description and requirements whole.</summary>
    public static IReadOnlyList<ProtonChange> Lines(JobText? before, JobText after)
    {
        var lines = new List<ProtonChange>();
        void Line(string label, string? was, string? now)
        {
            if (before is null ? now is not null : was != now)
            {
                lines.Add(new ProtonChange(label, before is null ? null : was ?? "none", now ?? "none"));
            }
        }

        Line("Title", before?.Title, after.Title);
        Line("Place", before is null ? null : $"{before.City}, {before.Country}", $"{after.City}, {after.Country}");
        Line("Workplace", before is null ? null : Words(before.Workplace), Words(after.Workplace));
        Line("Contract", before is null ? null : Words(before.ContractType), Words(after.ContractType));
        Line("Portfolio", before is null ? null : Words(before.Portfolio), Words(after.Portfolio));
        Line("Closes on", before is null ? null : Day(before.ClosesOn), Day(after.ClosesOn));
        Line("Description", ProtonText.Cut(before?.Description, 200), after.Description);
        var was = before?.Requirements ?? [];
        if (before is null || !was.Select(Requirement).SequenceEqual(after.Requirements.Select(Requirement)))
        {
            for (var i = 0; i < Math.Max(was.Count, after.Requirements.Count); i++)
            {
                lines.Add(new ProtonChange($"Requirement {i + 1}",
                    before is null ? null : i < was.Count ? Requirement(was[i]) : "none",
                    i < after.Requirements.Count ? Requirement(after.Requirements[i]) : "taken out"));
            }
        }

        return lines;
    }

    private static string Requirement(JobRequirementRequest r) => $"{(r.MustHave ? "must-have" : "nice-to-have")}: {r.Text}";

    private static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "none, open until closed by hand";

    private static string Words<T>(T value) where T : struct, Enum => SocialWords.Of(value).Replace('_', ' ');
}
