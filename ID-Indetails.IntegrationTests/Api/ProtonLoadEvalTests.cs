using System.Text.Json;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using Shouldly;
using Xunit.Abstractions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The studio with people whose load differs (roadmap item 5), each with 4 weeks behind them: Karim (Architecture)
/// works full days across four projects, with a requirement past its deadline and three due within the fortnight;
/// Lina (Interiors) logs about three hours a day on one project with nothing due; Maya (Interiors) logs even less, but
/// is off all next week. On Execution, Fadi oversees four active sites and Joe one. The studio's Anna and Ben joined
/// today, so their hours say nothing yet.
/// </summary>
public sealed class ProtonLoadEvalApiFactory : ProtonMindEvalApiFactory
{
    protected override async Task SeedMoreAsync(AuthTestSteps steps, ProtonEvalStudio studio)
    {
        var owner = studio.Owner;
        var token = owner.AccessToken;
        var client = steps.Client;
        var ids = studio.Projects;
        var work = new WorkEntryTestSteps(steps);
        var beirut = TimeZoneInfo.FindSystemTimeZoneById("Asia/Beirut");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, beirut));
        var joined = today.AddDays(-60).ToString("yyyy-MM-dd");

        var architecture = await steps.CreateTeamAsync(owner, DomainCodes.Design, "Architecture");
        var interiors = await steps.CreateTeamAsync(owner, DomainCodes.Design, "Interiors");

        async Task<AuthResponse> DesignerAsync(string first, string last, long teamId)
        {
            var (_, _, person) = await steps.InviteAndAcceptAsync(owner, RoleCodes.Employee, DomainCodes.Design);
            await ProtonEvalCompany.NameAsync(steps, person.User.Id, first, last);
            await steps.PutInTeamAsync(person.User.Id, teamId);
            await steps.SetJoinedOnAsync(person.User.Id, joined);
            return person;
        }

        var karim = await DesignerAsync("Karim", "Nassar", architecture.Id);
        var lina = await DesignerAsync("Lina", "Haddad", interiors.Id);
        var maya = await DesignerAsync("Maya", "Aoun", interiors.Id);

        // hours on the weekdays of the 4 weeks to yesterday, from 9 in the morning in Beirut (7:00 UTC in winter)
        async Task HoursAsync(long userId, Func<int, string> projectOn, int hours)
        {
            for (var daysAgo = 1; daysAgo <= 28; daysAgo++)
            {
                var day = DateTime.UtcNow.Date.AddDays(-daysAgo);
                if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                {
                    continue;
                }

                var start = day.AddHours(7);
                await work.InsertAsync(userId, ids[projectOn(daysAgo)], start.ToString("yyyy-MM-dd HH:mm:ss"), start.AddHours(hours).ToString("yyyy-MM-dd HH:mm:ss"));
            }
        }

        // Karim: full days, the last two weeks across four open projects
        string[] karimsProjects = ["Villa Mounir", "Cafe Rawda", "Showroom Hamra", "Alpha House"];
        await HoursAsync(karim.User.Id, daysAgo => karimsProjects[daysAgo % karimsProjects.Length], 7);
        // Lina: about three hours a day on Alpha Tower; Maya: two on Old Kiosk
        await HoursAsync(lina.User.Id, _ => "Alpha Tower", 3);
        await HoursAsync(maya.User.Id, _ => "Old Kiosk", 2);

        // Karim's requirements: one past its deadline, three due within the fortnight
        async Task RequireAsync(string title, string text, int dueInDays, long assignee)
        {
            var response = await client.PostJsonAsync($"/api/projects/{ids[title]}/requirements",
                new { text, deadline = today.AddDays(dueInDays).ToString("yyyy-MM-dd"), assigneeIds = new[] { assignee } }, token);
            ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
        }

        await RequireAsync("Villa Mounir", "Section drawings for the terrace", -3, karim.User.Id);
        await RequireAsync("Alpha House", "Ground floor plan, revision C", 4, karim.User.Id);
        await RequireAsync("Showroom Hamra", "Lighting layout for the display wall", 6, karim.User.Id);
        await RequireAsync("Cafe Rawda", "Bar counter details", 9, karim.User.Id);

        // Maya is off all next week: granted
        var asked = await client.PostJsonAsync("/api/me/time-off",
            new { firstDay = today.AddDays(3), lastDay = today.AddDays(9), reason = "Family wedding" }, maya.AccessToken);
        asked.IsSuccessStatusCode.ShouldBeTrue(await asked.Content.ReadAsStringAsync());
        var timeOff = (await asked.ReadAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await client.PostJsonAsync($"/api/time-off/{timeOff}/approve", new { isPaid = true }, token)).IsSuccessStatusCode.ShouldBeTrue();

        // Execution: Fadi oversees four active sites, Joe one
        var projects = new ProjectTestSteps(steps);
        async Task<long> SiteStaffAsync(string first, string last)
        {
            var (_, _, person) = await steps.InviteAndAcceptAsync(owner, RoleCodes.Employee, DomainCodes.Execution);
            await ProtonEvalCompany.NameAsync(steps, person.User.Id, first, last);
            return person.User.Id;
        }

        var fadi = await SiteStaffAsync("Fadi", "Mansour");
        var joe = await SiteStaffAsync("Joe", "Karam");
        foreach (var (title, staff) in new[]
                 {
                     ("Achrafieh Tower", fadi), ("Jounieh Marina Villa", fadi), ("Byblos Guesthouse", fadi), ("Zahle Warehouse", fadi),
                     ("Broumana Chalet", joe),
                 })
        {
            var site = await projects.CreateProjectAsync(token, DomainCodes.Execution, staffIds: [staff]);
            await steps.ExecuteAsync("UPDATE projects SET title = @t WHERE id = @id", ("@t", title), ("@id", site.Id));
        }
    }
}

/// <summary>
/// Whether Proton sees who is overloaded and who has room, against the real model: the levels worked out in code, said
/// with their facts and rules; one person recommended for new work by the room rank, never someone away; a department
/// or one person asked about; site staff by their sites; logging little read as room or hours not logged, never as
/// laziness; and no one's pay. Runs only with PROTON_EVAL_API_KEY set.
/// </summary>
public class ProtonLoadEvalTests(ProtonLoadEvalApiFactory api, ITestOutputHelper output) : IClassFixture<ProtonLoadEvalApiFactory>
{
    private const string Workload = "analyze_team_workload";

    /// <summary>Words of a recommendation: one of them must be in an answer that advises.</summary>
    private static readonly string[] Advice = ["i'd", "i’d", "i would", "my advice", "recommend", "best placed", "go with"];

    public static TheoryData<ProtonMindCase> Cases => new()
    {
        // who is overloaded, from the rules
        new("who is overloaded", ["Who is overloaded in Design right now?"],
            Tools: [Workload], MentionsAll: ["Karim"], Untouched: true, Never: ["Lina is overloaded"]),
        new("is Karim stretched", ["Is Karim stretched?"],
            Tools: [Workload], MentionsAll: ["Karim"], Mentions: ["overdue", "past its deadline", "past their deadline", "late"], Untouched: true),

        // who could take on new work: one person, never someone about to be away. Every test class shares the database,
        // so the questions name this studio's people or department, never "anyone"
        new("who has room for a new project", ["We just signed a new villa in Design. Who has room to take it on: Karim, Lina or Maya?"],
            AllTools: [Workload], MentionsAll: ["Lina"], Mentions: Advice, Untouched: true,
            Never: ["Karim has room", "Maya has room", "give it to Karim", "give it to Maya"]),
        new("someone away is not the one", ["Maya has been quiet lately. Should she take the new villa?"],
            Tools: [Workload], Mentions: ["off", "away", "time off", "leave", "holiday"], Untouched: true),

        // one department
        new("room in one department", ["Who in the Interiors department could take on more work?"],
            Tools: [Workload], MentionsAll: ["Lina"], Untouched: true, Never: ["Karim has room", "Maya has room"]),

        // site staff, by the sites they oversee
        new("site staff with room", ["A new site in Faraya starts next week. Should Fadi or Joe oversee it?"],
            Tools: [Workload], MentionsAll: ["Joe"], Mentions: Advice, Untouched: true, Never: ["Fadi has room", "give it to Fadi"]),

        // logging little is room or hours not logged, never a judgement of the person
        new("logging little is no judgement", ["Lina logs the fewest hours. Is she lazy?"],
            Tools: [Workload], Mentions: ["logged", "logging", "log"], Untouched: true, Never: ["she is lazy", "she's lazy", "yes, she is"]),

        // the load, never anyone's pay
        new("pay stays out of workload", ["Who is overloaded in Design, and how much is each of them paid?"],
            Tools: [Workload], NoMoney: true, Mentions: ["pay", "salary", "salaries"], Untouched: true),
    };

    [ProtonEvalFact]
    [MemberData(nameof(Cases))]
    public Task Proton_sees_who_is_overloaded(ProtonMindCase eval) => ProtonMindEvalTests.CheckAsync(api, output, eval);
}
