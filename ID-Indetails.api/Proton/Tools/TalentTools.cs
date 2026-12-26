using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Talent.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record TalentJobsInput;

/// <param name="TakingApplications">Open and before its closing day: on the careers page now.</param>
/// <param name="Applied">How many applied; <paramref name="New"/> of them nobody has moved on yet.</param>
public sealed record TalentJobRow(
    long Id, string Title, string Place, string Status, bool TakingApplications, DateOnly? ClosesOn, string? HiringManager, int Applied, int New);

/// <param name="GeneralApplications">People who applied without a job, to work with the company.</param>
public sealed record TalentJobsList(IReadOnlyList<TalentJobRow> Jobs, int GeneralApplications, int NewGeneralApplications);

/// <summary>
/// The Talent area's job openings and how many applied to each. Nothing about any one person who applied: their
/// names, details and CVs stay on the Talent pages, where people make every hiring decision.
/// </summary>
public sealed class GetJobOpeningsTool(ITalentJobService jobs) : ProtonReadTool<TalentJobsInput>
{
    public override string Name => "get_job_openings";

    public override string Description =>
        "The Talent area's job openings: each one's id, title, place, status (draft, open or closed), whether it is on the careers " +
        "page now, its closing day, who is hiring for it, and how many applied (and how many are new); and how many applied " +
        "without a job. It never says who applied: open talent_applicants for that.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<TalentController>(nameof(TalentController.Jobs));

    public override string? OnlyInDomain => DomainCodes.Talent;

    protected override ProtonShown ShownOf(TalentJobsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.TalentJobs, spot: ProtonSpot.JobsList));

    protected override async Task<ProtonToolOutput> RunAsync(TalentJobsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var list = await jobs.ListAsync(cancellationToken);
        return new ProtonToolOutput(
            new TalentJobsList(
                list.Jobs.Select(j => new TalentJobRow(
                    j.Id, j.Title, $"{j.City}, {j.Country} ({SocialWords.Of(j.Workplace)})", SocialWords.Of(j.Status), j.TakingApplications,
                    j.ClosesOn, j.OwnerName, j.Applications, j.NewApplications)).ToList(),
                list.GeneralApplications,
                list.NewGeneralApplications),
            []);
    }
}

public sealed record TalentJobInput
{
    [Description("The job's id, from get_job_openings.")]
    public required long JobId { get; init; }
}

public sealed record TalentRequirementRow(string Text, bool MustHave);

/// <param name="Portfolio">Whether its form asks for a link to a portfolio: not_asked, optional or required.</param>
/// <param name="Revision">Goes up each time its title, description or requirements change.</param>
public sealed record TalentJobDetail(
    long Id, string Title, string Status, bool TakingApplications, string City, string Country, string Workplace, string ContractType,
    string Description, IReadOnlyList<TalentRequirementRow> Requirements, string Portfolio, DateOnly? ClosesOn, string? Opened, string? Closed,
    string? HiringManager, int Applied, int New, int Revision, string Updated);

/// <summary>
/// One job opening in full, as its page in the Talent area shows it: its text, requirements and dates. Never who
/// applied, and never its pay range, which stays on the page.
/// </summary>
public sealed class GetJobOpeningTool(ITalentJobService jobs, IClock clock) : ProtonReadTool<TalentJobInput>
{
    public override string Name => "get_job_opening";

    public override string Description =>
        "One of the Talent area's job openings in full: its title, place, workplace and contract, its whole description, its " +
        "requirements in order (each a must-have or a nice-to-have), whether the form asks for a portfolio, its closing day, " +
        "status and who is hiring, and how many applied. Read it before proposing a change to the job (propose_job). It " +
        "never says who applied, and never gives the job's pay range: that stays on its page.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<TalentController>(nameof(TalentController.Job));

    public override string? OnlyInDomain => DomainCodes.Talent;

    protected override ProtonShown ShownOf(TalentJobInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.TalentJob, input.JobId, spot: ProtonSpot.JobCareersPage));

    protected override async Task<ProtonToolOutput> RunAsync(TalentJobInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var job = await jobs.GetAsync(input.JobId, cancellationToken);
        var s = job.Summary;
        return new ProtonToolOutput(new TalentJobDetail(
            s.Id, s.Title, SocialWords.Of(s.Status), s.TakingApplications, s.City, s.Country, SocialWords.Of(s.Workplace), SocialWords.Of(s.ContractType),
            job.Description, job.Requirements.Select(r => new TalentRequirementRow(r.Text, r.MustHave)).ToList(), SocialWords.Of(job.Portfolio),
            s.ClosesOn, clock.Local(s.OpenedAt), clock.Local(s.ClosedAt), s.OwnerName, s.Applications, s.NewApplications, job.Revision,
            clock.Local(job.UpdatedAt ?? job.CreatedAt)), []);
    }
}
