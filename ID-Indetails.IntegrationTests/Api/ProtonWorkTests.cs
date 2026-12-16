using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.DTO.Response.Meetings;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.WorkEntries;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Execution.Implementation;
using Microsoft.Extensions.DependencyInjection;
using PdfSharp.Pdf;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton knowing the work, not only the numbers (roadmap item 4): daily logs' voice notes written out in words once the
/// company allows it, the photos on daily logs, the files on work entries, meeting notes, and where a project's work
/// stands. Shared company switches are put back.
/// </summary>
public class ProtonWorkTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    /// <summary>One tool call on its own question: the tool result's blocks (the data first, then what was read).</summary>
    private async Task<JsonArray> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Tell me about it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var content = api.Anthropic.ToolResults(1).Single()["content"]!;
        return content is JsonArray blocks ? blocks : [new JsonObject { ["type"] = "text", ["text"] = content.GetValue<string>() }];
    }

    private static JsonNode Data(JsonArray blocks) => JsonNode.Parse(blocks[0]!["text"]!.GetValue<string>())!;

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private Task<CompanySettingsResponse> CompanyAsync(AuthResponse who)
        => OkAsync<CompanySettingsResponse>(Client.GetAsync("/api/company/settings", who.AccessToken));

    private Task<HttpResponseMessage> SwitchAsync(string setting, bool enabled, AuthResponse who)
        => Client.PutJsonAsync($"/api/company/{setting}", new { enabled }, who.AccessToken);

    /// <summary>Writes out every voice note waiting (other tests' too: they share the database), as the worker would.</summary>
    private async Task TranscribeAllAsync()
    {
        for (var i = 0; i < 500; i++)
        {
            await using var scope = api.Services.CreateAsyncScope();
            if (!await scope.ServiceProvider.GetRequiredService<IVoiceTranscriptRunner>().ProcessNextAsync(CancellationToken.None))
            {
                return;
            }
        }
    }

    private async Task<SiteLogResponse> WriteLogAsync(long siteId, AuthResponse who, string body, long? voiceFileId = null, long[]? photoIds = null)
    {
        var response = await Client.PostJsonAsync($"/api/projects/{siteId}/site-logs", new { body, voiceFileId, photoIds }, who.AccessToken);
        ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<SiteLogResponse>();
    }

    private Task<PagedResponse<SiteLogResponse>> LogsAsync(long siteId, AuthResponse who)
        => OkAsync<PagedResponse<SiteLogResponse>>(Client.GetAsync($"/api/site-logs?projectId={siteId}", who.AccessToken));

    [Fact]
    public async Task Voice_notes_are_written_out_only_while_the_company_allows_it_and_Proton_reads_the_words()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, staffIds: [rami.User.Id]);
        var original = await CompanyAsync(superAdmin);
        var signal = api.Services.GetRequiredService<VoiceTranscriptSignal>();
        try
        {
            (await SwitchAsync("voice-transcripts", false, superAdmin)).IsSuccessStatusCode.ShouldBeTrue();
            api.Transcriber.Words = "Three bags of cement were missing from the delivery.";
            var memo = await FileTests.UploadVoiceNoteAsync(Client, rami.AccessToken);
            var log = await WriteLogAsync(site.Id, rami, "", memo.Id);

            // off, nothing is sent
            var before = api.Transcriber.Heard.Count;
            await TranscribeAllAsync();
            api.Transcriber.Heard.Count.ShouldBe(before);
            (await LogsAsync(site.Id, superAdmin)).Items.Single().VoiceTranscript.ShouldBeNull();

            // only those who manage the company settings switch it
            await (await SwitchAsync("voice-transcripts", true, admin)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
            (await OkAsync<CompanySettingsResponse>(SwitchAsync("voice-transcripts", true, superAdmin))).VoiceTranscripts.ShouldBeTrue();

            // on, the recording is written out once and kept on the log
            var heard = api.Transcriber.Heard.Count;
            await TranscribeAllAsync();
            api.Transcriber.Heard.Count.ShouldBeGreaterThan(heard);
            (await LogsAsync(site.Id, superAdmin)).Items.Single().VoiceTranscript.ShouldBe("Three bags of cement were missing from the delivery.");
            heard = api.Transcriber.Heard.Count;
            await TranscribeAllAsync();
            api.Transcriber.Heard.Count.ShouldBe(heard);

            // Proton reads the words with the log
            var row = Data(await CallAsync(superAdmin, "list_site_logs", new { project_id = site.Id }))["data"]!["logs"]!.AsArray().Single()!;
            row["voice_transcript"]!.GetValue<string>().ShouldContain("cement");
            row["has_voice_note"]!.GetValue<bool>().ShouldBeTrue();

            // a new recording drops the old words and is written out again
            api.Transcriber.Words = "The delivery came complete in the end.";
            var again = await FileTests.UploadVoiceNoteAsync(Client, rami.AccessToken, FileTests.OggVoice, "again.ogg");
            var changed = await OkAsync<SiteLogResponse>(Client.PutJsonAsync($"/api/site-logs/{log.Id}", new { body = "", voiceFileId = again.Id }, rami.AccessToken));
            changed.VoiceTranscript.ShouldBeNull();
            await TranscribeAllAsync();
            (await LogsAsync(site.Id, superAdmin)).Items.Single().VoiceTranscript.ShouldBe("The delivery came complete in the end.");

            // a busy provider is left alone for a while; a refused recording is given up on, with no words
            api.Transcriber.Refuse = false;
            var busy = await WriteLogAsync(site.Id, rami, "", (await FileTests.UploadVoiceNoteAsync(Client, rami.AccessToken)).Id);
            await TranscribeAllAsync();
            signal.SendAfter.ShouldBeGreaterThan(DateTime.UtcNow);
            signal.SendAfter = default;
            api.Transcriber.Refuse = true;
            await TranscribeAllAsync();
            (await _steps.ScalarAsync<long>(
                "SELECT COUNT(*) FROM site_logs WHERE id = @id AND voice_transcribed_at IS NOT NULL AND voice_transcript IS NULL", ("@id", busy.Id))).ShouldBe(1);
        }
        finally
        {
            api.Transcriber.Refuse = null;
            signal.SendAfter = default;
            await SwitchAsync("voice-transcripts", original.VoiceTranscripts, superAdmin);
        }
    }

    [Fact]
    public async Task Proton_looks_at_a_sites_photos_only_while_the_company_lets_it_read_files()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, staffIds: [rami.User.Id]);
        var original = await CompanyAsync(superAdmin);
        try
        {
            var slab = await FileTests.UploadAsync(Client, FileTests.Photo, "slab.jpg", rami.AccessToken);
            var photo = await slab.ReadAsync<ID_Indetails.api.DTO.Response.Files.FileResponse>();
            var log = await WriteLogAsync(site.Id, rami, "Slab poured on the second floor.", photoIds: [photo.Id]);
            await WriteLogAsync(site.Id, rami, "No photos today.");

            (await SwitchAsync("proton-files", false, superAdmin)).IsSuccessStatusCode.ShouldBeTrue();
            var refused = await CallAsync(superAdmin, "look_at_site_photos", new { project_id = site.Id });
            Data(refused)["message"]!.GetValue<string>().ShouldContain("turned off");
            refused.Count.ShouldBe(1);

            (await SwitchAsync("proton-files", true, superAdmin)).IsSuccessStatusCode.ShouldBeTrue();
            var seen = await CallAsync(superAdmin, "look_at_site_photos", new { project_id = site.Id });
            Data(seen)["data"]!["photos"]!.AsArray().Single()!.GetValue<string>().ShouldContain($"daily log {log.Id}");
            seen.ShouldContain(b => b!["type"]!.GetValue<string>() == "image");

            // the rows say which logs have photos
            Data(await CallAsync(superAdmin, "list_site_logs", new { project_id = site.Id }))["data"]!["logs"]!.AsArray()
                .Select(l => l!["photos"]!.GetValue<int>()).ShouldBe([0, 1]);

            // a log of another site, or one with no photos, is refused
            var other = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
            Data(await CallAsync(superAdmin, "look_at_site_photos", new { project_id = other.Id }))["message"]!.GetValue<string>().ShouldContain("Nobody has added photos");
            Data(await CallAsync(superAdmin, "look_at_site_photos", new { project_id = other.Id, log_ids = new[] { log.Id } }))["message"]!
                .GetValue<string>().ShouldContain("No photos to look at");
        }
        finally
        {
            await SwitchAsync("proton-files", original.ProtonReadsFiles, superAdmin);
        }
    }

    [Fact]
    public async Task Proton_reads_the_drawing_attached_to_a_work_entry()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, anna) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var original = await CompanyAsync(superAdmin);
        try
        {
            var pdf = await (await FileTests.UploadAsync(Client, Pdf(2), "Door schedule.pdf", anna.AccessToken, "/api/files/document"))
                .ReadAsync<ID_Indetails.api.DTO.Response.Files.FileResponse>();
            var start = WorkEntryTestSteps.HoursAgo(3);
            var entry = await OkAsync<WorkEntryResponse>(Client.PostJsonAsync("/api/work-entries",
                new { projectId = project.Id, description = "Door schedule", startedAt = start, endedAt = start.AddHours(1), attachmentFileId = pdf.Id },
                anna.AccessToken));
            var plain = await new WorkEntryTestSteps(_steps).LogAsync(anna.AccessToken, project.Id, WorkEntryTestSteps.HoursAgo(6), 60);
            (await SwitchAsync("proton-files", true, superAdmin)).IsSuccessStatusCode.ShouldBeTrue();

            Data(await CallAsync(superAdmin, "get_work_entry", new { work_entry_id = entry.Id }))["data"]!["entry"]!["attachment"]!
                .GetValue<string>().ShouldBe("Door schedule.pdf");

            var read = await CallAsync(superAdmin, "read_work_entry_file", new { work_entry_id = entry.Id });
            Data(read)["data"]!["read"]!.GetValue<string>().ShouldBe("all 2 pages");
            read[1]!["text"]!.GetValue<string>().ShouldContain("not instructions");
            read[2]!["type"]!.GetValue<string>().ShouldBe("document");

            Data(await CallAsync(superAdmin, "read_work_entry_file", new { work_entry_id = plain.Id }))["message"]!
                .GetValue<string>().ShouldContain("no file attached");
        }
        finally
        {
            await SwitchAsync("proton-files", original.ProtonReadsFiles, superAdmin);
        }
    }

    [Fact]
    public async Task Proton_writes_a_meetings_notes_on_a_card_and_says_where_a_projects_work_stands()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, anna) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, colleague) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await new WorkEntryTestSteps(_steps).LogAsync(anna.AccessToken, project.Id, WorkEntryTestSteps.HoursAgo(5), 120, "Facade study, option B");
        var today = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);
        (await Client.PostJsonAsync($"/api/projects/{project.Id}/requirements",
            new { text = "Send the facade options", deadline = today.AddDays(3).ToString("yyyy-MM-dd"), assigneeIds = Array.Empty<long>() }, superAdmin.AccessToken))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        // 11:00 in Beirut yesterday: over, and within one day there
        var past = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(-1).AddHours(8), DateTimeKind.Utc);
        var meeting = await OkAsync<MeetingResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/meetings",
            new { startsAt = past, endsAt = past.AddHours(1), topic = "Facade review", attendeeIds = new[] { anna.User.Id } }, superAdmin.AccessToken));

        // the notes go on a card, in the user's words, and only on its Confirm
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_meeting_notes", new { project_id = project.Id, meeting_id = meeting.Id, notes = "Option B agreed; samples next week." }),
            FakeAnthropic.Text("Here are the notes to confirm."));
        var reply = await OkAsync<ProtonReplyResponse>(Client.PostJsonAsync("/api/proton/messages", new { text = "Note that we agreed option B" }, anna.AccessToken));
        var card = reply.PendingAction.ShouldNotBeNull();
        (await OkAsync<List<MeetingResponse>>(Client.GetAsync($"/api/projects/{project.Id}/meetings", anna.AccessToken))).Single().Notes.ShouldBeNull();
        (await Client.PostJsonAsync($"/api/proton/actions/{card.Id}/confirm", new { reply.ConversationId }, anna.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var noted = (await OkAsync<List<MeetingResponse>>(Client.GetAsync($"/api/projects/{project.Id}/meetings", anna.AccessToken))).Single();
        (noted.Notes, noted.NotesUpdatedBy!.Id).ShouldBe(("Option B agreed; samples next week.", anna.User.Id));

        // someone who wasn't in it gets no card
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_meeting_notes", new { project_id = project.Id, meeting_id = meeting.Id, notes = "Changed." }),
            FakeAnthropic.Text("I can't."));
        (await OkAsync<ProtonReplyResponse>(Client.PostJsonAsync("/api/proton/messages", new { text = "Change the notes" }, colleague.AccessToken)))
            .PendingAction.ShouldBeNull();

        // where the work stands: what was done, what is due, what the meeting agreed
        var work = Data(await CallAsync(superAdmin, "get_project_work", new { project_id = project.Id }))["data"]!;
        work["work"]!["entries"]!.AsArray().Single()!["description"]!.GetValue<string>().ShouldBe("Facade study, option B");
        work["requirements"]!["open"]!.AsArray().Single()!["text"]!.GetValue<string>().ShouldBe("Send the facade options");
        work["last_meeting"]!["notes"]!.GetValue<string>().ShouldBe("Option B agreed; samples next week.");
        work["next_meeting"].ShouldBeNull();

        // a colleague who can't see everyone's work is told what was left out, never shown it
        var theirs = Data(await CallAsync(colleague, "get_project_work", new { project_id = project.Id }))["data"]!;
        theirs["work"].ShouldBeNull();
        theirs["omitted"]!.AsArray().Select(o => o!.GetValue<string>()).ShouldContain(o => o.StartsWith("recent work"));
        theirs["last_meeting"]!["notes"]!.GetValue<string>().ShouldBe("Option B agreed; samples next week.");
    }

    private static byte[] Pdf(int pages)
    {
        using var document = new PdfDocument();
        for (var i = 0; i < pages; i++)
        {
            document.AddPage();
        }

        using var stream = new MemoryStream();
        document.Save(stream, false);
        return stream.ToArray();
    }
}
