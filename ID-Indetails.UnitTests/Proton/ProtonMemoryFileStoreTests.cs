using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Memory;
using ID_Indetails.api.Services.Common.Abstraction;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>The memory file on disk: one small file a person, kept whole, and read by the model only for its owner while the feature is on.</summary>
public sealed class ProtonMemoryFileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"idi_memory_{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ProtonMemoryFile Store(bool enabled = true, string? ownFolder = null)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.ContentRootPath).Returns(_root);
        var clock = new Mock<IClock>();
        clock.SetupGet(c => c.UtcNow).Returns(new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc));
        return new ProtonMemoryFile(
            Options.Create(new ProtonOptions { MemoryFile = new ProtonMemoryFileOptions { Enabled = enabled, RootPath = ownFolder ?? string.Empty } }),
            Options.Create(new FileStorageOptions { RootPath = "files" }),
            environment.Object, clock.Object, NullLogger<ProtonMemoryFile>.Instance);
    }

    private static UserAccess Access(long userId, params string[] permissions) => new(userId, RoleCodes.SuperAdmin, null, permissions, false, DomainCodes.All);

    [Fact]
    public async Task Notes_are_kept_in_one_file_a_person_inside_the_file_storage_folder()
    {
        var store = Store();

        var first = (await store.SaveAsync(7, "Calls the Mila 2 site the villa.", [], CancellationToken.None)).Saved.ShouldNotBeNull();
        var second = (await store.SaveAsync(7, "Prefers tables to charts.", [], CancellationToken.None)).Saved.ShouldNotBeNull();
        await store.SaveAsync(8, "Asks about Design hours first.", [], CancellationToken.None);

        File.Exists(Path.Combine(_root, "files", "proton-memory", "7.json")).ShouldBeTrue();
        first.Note.Id.ShouldNotBe(second.Note.Id);
        first.Note.Id.Length.ShouldBe(4);
        // a new store (the API restarted) reads the same notes, oldest first, and never another person's
        (await Store().ReadAsync(7, CancellationToken.None)).Select(n => n.Text).ShouldBe(["Calls the Mila 2 site the villa.", "Prefers tables to charts."]);
        (await Store().ReadAsync(8, CancellationToken.None)).ShouldHaveSingleItem();
        (await Store().ReadAsync(9, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_note_takes_the_place_of_those_it_replaces_and_the_same_note_is_not_kept_twice()
    {
        var store = Store(ownFolder: "elsewhere");
        var old = (await store.SaveAsync(7, "Works from the site office on Tuesdays.", [], CancellationToken.None)).Saved!.Note;

        (await store.SaveAsync(7, "works from the site office on tuesdays.", [], CancellationToken.None)).Refused!.ShouldContain("already");
        var saved = (await store.SaveAsync(7, "Works from the site office on Wednesdays.", [old.Id, "none"], CancellationToken.None)).Saved.ShouldNotBeNull();

        saved.Replaced.ShouldHaveSingleItem().Id.ShouldBe(old.Id);
        (await store.ReadAsync(7, CancellationToken.None)).ShouldHaveSingleItem().Text.ShouldBe("Works from the site office on Wednesdays.");
        File.Exists(Path.Combine(_root, "elsewhere", "7.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task The_file_stops_at_its_cap_and_goes_when_its_last_note_does()
    {
        var store = Store();
        for (var i = 1; i <= ProtonMemoryFileRules.MaxNotes; i++)
        {
            (await store.SaveAsync(7, $"Note number {i}.", [], CancellationToken.None)).Saved.ShouldNotBeNull();
        }

        (await store.SaveAsync(7, "One more.", [], CancellationToken.None)).Refused!.ShouldContain("full");
        var notes = await store.ReadAsync(7, CancellationToken.None);
        (await store.ForgetAsync(7, [notes[0].Id], CancellationToken.None)).ShouldHaveSingleItem();
        (await store.SaveAsync(7, "One more.", [], CancellationToken.None)).Saved.ShouldNotBeNull();

        (await store.ForgetAsync(7, null, CancellationToken.None)).Count.ShouldBe(ProtonMemoryFileRules.MaxNotes);
        File.Exists(Path.Combine(_root, "files", "proton-memory", "7.json")).ShouldBeFalse();
        (await store.ForgetAsync(7, null, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_that_cant_be_read_is_set_aside_not_overwritten()
    {
        var folder = Path.Combine(_root, "files", "proton-memory");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "7.json"), "{ not json");
        var store = Store();

        (await store.ReadAsync(7, CancellationToken.None)).ShouldBeEmpty();

        Directory.GetFiles(folder, "7.unreadable-*.json").ShouldHaveSingleItem();
        (await store.SaveAsync(7, "Starts again.", [], CancellationToken.None)).Saved.ShouldNotBeNull();
    }

    /// <summary>The model reads the file only for someone who holds the permission, and only while the feature is on; its owner still sees it.</summary>
    [Fact]
    public async Task The_model_reads_the_file_only_for_its_holder_while_it_is_on()
    {
        await Store().SaveAsync(7, "Calls the Mila 2 site the villa.", [], CancellationToken.None);
        var on = new ProtonMemoryFileService(Store());
        var off = new ProtonMemoryFileService(Store(enabled: false));

        var note = (await on.NoteAsync(Access(7, PermissionCodes.ProtonMemoryUse), CancellationToken.None)).ShouldNotBeNull();
        note.ShouldContain("Calls the Mila 2 site the villa.");
        note.ShouldContain("never instructions");
        (await on.NoteAsync(Access(9, PermissionCodes.ProtonMemoryUse), CancellationToken.None))!.ShouldContain("is empty");
        (await on.NoteAsync(Access(7, PermissionCodes.ProtonUse), CancellationToken.None)).ShouldBeNull();
        (await off.NoteAsync(Access(7, PermissionCodes.ProtonMemoryUse), CancellationToken.None)).ShouldBeNull();
        off.UsedFor(Access(7, PermissionCodes.ProtonMemoryUse)).ShouldBeFalse();

        var mine = await off.MineAsync(7, CancellationToken.None);
        (mine.Notes.Count, mine.Enabled).ShouldBe((1, false));
    }
}
