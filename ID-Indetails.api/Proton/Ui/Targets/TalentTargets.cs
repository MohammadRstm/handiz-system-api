using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Talent;
using ID_Indetails.api.DTO.Response.Talent;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Talent.Abstraction;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// The Talent area: the company's job openings, shown on the website's careers page, and the people who applied. A
/// service, so nothing here carries a business. Only a person moves an application on.
/// </summary>
public static class TalentTargets
{
    public static readonly ProtonTargetArea Area = new(
        "Talent",
        "the company's hiring: job openings and who applied",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.TalentJobs] = new("the job openings", "the jobs on the careers page (job_id for one)",
                ProtonEndpoint.Of<TalentController>(nameof(TalentController.Jobs)), DomainCodes.Talent, Company: true),
            [ProtonPage.TalentApplicants] = new("the people who applied", "where hiring decisions are made; job_id for one job's",
                ProtonEndpoint.Of<TalentController>(nameof(TalentController.Applications)), DomainCodes.Talent, Company: true),
            [ProtonPage.TalentStaff] = new("the Talent area's staff", "the Talent area's admins",
                ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List)), DomainCodes.Talent, Company: true),
            [ProtonPage.TalentSettings] = new("the Talent area's settings", "the Talent area's settings page",
                null, DomainCodes.Talent, Company: true),
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            [ProtonSurface.NewTalentJob] = new("the new job form", "write a new job opening",
                ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.CreateJob)), OnlyIn: DomainCodes.Talent),
            [ProtonSurface.EditTalentJob] = new("the job's form", "change a job opening's text",
                ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.UpdateJob)), ProtonRefType.TalentJob, DomainCodes.Talent),
            [ProtonSurface.TalentCv] = new("the applicant's CV", "an applicant's CV itself, in its window; opening downloads nothing",
                ProtonEndpoint.Of<TalentController>(nameof(TalentController.Cv)), ProtonRefType.TalentApplication, DomainCodes.Talent),
            [ProtonSurface.AddTalentApplicant] = new("the add applicant form", "add someone who applied by other means, with their CV",
                ProtonEndpoint.OfWrite<TalentController>(nameof(TalentController.AddApplication)), OnlyIn: DomainCodes.Talent),
            [ProtonSurface.InviteTalentStaff] = new("the Talent invite form", "invite an admin to the Talent area",
                ProtonEndpoint.OfWrite<InvitationsController>(nameof(InvitationsController.Create)), OnlyIn: DomainCodes.Talent, EmailsSomeone: true),
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.TalentJob] = new("job opening", "one job opening (not Design work) with its applicants",
                ProtonEndpoint.Of<TalentController>(nameof(TalentController.Job)),
                ProtonEndpoint.Of<TalentController>(nameof(TalentController.Jobs)), Area: DomainCodes.Talent),
            [ProtonRefType.TalentApplication] = new("application", "one person's application to a job or the general pool, with their CV",
                ProtonEndpoint.Of<TalentController>(nameof(TalentController.Application)),
                ProtonEndpoint.Of<TalentController>(nameof(TalentController.Applications)), Area: DomainCodes.Talent),
        });
}

/// <summary>Reads the Talent area's job openings and applications through their services, as its pages do. Only Talent staff reach them; nothing here moves, rejects or emails anyone.</summary>
public sealed class TalentRecordReader(ITalentJobService jobs, ITalentApplicationService applications) : IProtonRecordReader
{
    public bool Reads(ProtonRefType type) => type is ProtonRefType.TalentJob or ProtonRefType.TalentApplication;

    public async Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (type == ProtonRefType.TalentApplication)
        {
            var application = await applications.GetAsync(id, cancellationToken);
            var shown = new ProtonRef(type, application.Id, ApplicationName(application.Name, application.JobTitle), DomainCodes.Talent);
            return new ProtonOpenable(shown, ProtonUiCommand.Open(shown));
        }

        var job = await jobs.GetAsync(id, cancellationToken);
        var record = new ProtonRef(ProtonRefType.TalentJob, job.Summary.Id, job.Summary.Title, DomainCodes.Talent);
        return new ProtonOpenable(record, ProtonUiCommand.Open(record));
    }

    public async Task<IReadOnlyList<FoundRecord>> SearchAsync(
        ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (type == ProtonRefType.TalentApplication)
        {
            return await SearchApplicationsAsync(text, max, cancellationToken);
        }

        return (await jobs.ListAsync(cancellationToken)).Jobs
            .Where(j => j.Title.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(max)
            .Select(j => new FoundRecord(ProtonRefType.TalentJob, j.Id, j.Title, DomainCodes.Talent, j.Status.ToString()))
            .ToList();
    }

    /// <summary>"Sara Khoury, Site architect", or "..., general" for the general pool.</summary>
    public static string ApplicationName(string applicant, string? jobTitle) => $"{applicant}, {(string.IsNullOrWhiteSpace(jobTitle) ? "general" : jobTitle)}";

    /// <summary>
    /// The applications page has no name search: the general pool and each job that has applicants, closed ones too
    /// (their applicants stay on the page), are listed (a call each) and matched by name here.
    /// </summary>
    private async Task<IReadOnlyList<FoundRecord>> SearchApplicationsAsync(string text, int max, CancellationToken cancellationToken)
    {
        var lists = new List<IReadOnlyList<JobApplicationResponse>> { (await applications.ListAsync(new JobApplicationsQuery(), cancellationToken)).Applications };
        foreach (var job in (await jobs.ListAsync(cancellationToken)).Jobs.Where(j => j.Applications > 0))
        {
            lists.Add((await applications.ListAsync(new JobApplicationsQuery { JobId = job.Id }, cancellationToken)).Applications);
        }

        return MatchByName(lists.SelectMany(l => l), text, max);
    }

    public static IReadOnlyList<FoundRecord> MatchByName(IEnumerable<JobApplicationResponse> all, string text, int max) =>
        all.Where(a => a.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .DistinctBy(a => a.Id)
            .Take(max)
            .Select(a => new FoundRecord(ProtonRefType.TalentApplication, a.Id, ApplicationName(a.Name, a.JobTitle), DomainCodes.Talent, a.Status.ToString()))
            .ToList();
}

/// <summary>The item the Talent area's windows open on, checked as their pages check it. None is checked yet.</summary>
public sealed class TalentSurfaceRules : IProtonSurfaceRules
{
    public bool Checks(ProtonSurface surface) => false;

    public Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken) =>
        Task.FromResult<long?>(null);
}
