using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Services.Common.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Memory;

/// <summary>One note in someone's memory file.</summary>
/// <param name="Id">Short, so Proton and the app can name the note.</param>
public sealed record ProtonMemoryNote(string Id, string Text, DateTime SavedAt);

/// <summary>What a save did: the note kept, and the notes it took the place of.</summary>
public sealed record ProtonMemorySaved(ProtonMemoryNote Note, IReadOnlyList<ProtonMemoryNote> Replaced);

/// <summary>
/// One change Proton made to the person's memory file while it wrote an answer. The reply carries each, so the chat
/// shows it and a voice conversation says it: nothing is saved about someone without their being told.
/// </summary>
/// <param name="NoteId">The note, for taking it back.</param>
/// <param name="Text">The note as it reads.</param>
public sealed record ProtonMemoryChange(Enums.ProtonMemoryChangeKind Kind, string NoteId, string Text)
{
    /// <summary>For a save: the older notes it took the place of, as they read.</summary>
    public IReadOnlyList<string> Replaced { get; init; } = [];
}

/// <summary>
/// The memory file Proton keeps for a person who holds <c>proton_memory:use</c> (super admins by default; decided
/// 14 December 2026): notes it takes by itself from what they tell it, read with every question of theirs. One small
/// JSON file a person on the server's disk, named by their id (never by anything a request sends), under the file
/// storage's own folder so it lives on the same volume and is never served. <see cref="ProtonMemoryFileRules"/> says
/// what a note may hold and how big the file may get.
/// <para>
/// It is written straight to disk, not through the content store: the read-only guard a question runs under is about
/// the company's data, and this file is Proton's own. One API instance is assumed, as for the conversations.
/// </para>
/// </summary>
public sealed class ProtonMemoryFile(
    IOptions<ProtonOptions> options, IOptions<FileStorageOptions> files, IHostEnvironment environment, IClock clock, ILogger<ProtonMemoryFile> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly ConcurrentDictionary<long, SemaphoreSlim> Locks = new();

    // worked out when a file is first touched: its own folder, or one inside the file storage's root
    private readonly Lazy<string> _root = new(() => Path.GetFullPath(Path.Combine(
        environment.ContentRootPath,
        options.Value.MemoryFile.RootPath is { Length: > 0 } own ? own : Path.Combine(files.Value.RootPath, "proton-memory"))));

    public bool Enabled => options.Value.MemoryFile.Enabled;

    /// <summary>The person's notes, oldest first. Empty when they have none.</summary>
    public async Task<IReadOnlyList<ProtonMemoryNote>> ReadAsync(long userId, CancellationToken cancellationToken)
    {
        var gate = await EnterAsync(userId, cancellationToken);
        try
        {
            return await LoadAsync(userId, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Adds a note, taking the place of those named in <paramref name="replaces"/> (ids the file doesn't hold are
    /// ignored). The text has already passed <see cref="ProtonMemoryFileRules.Problem"/>.
    /// </summary>
    /// <returns>What was saved, or why the file can't take it.</returns>
    public async Task<(ProtonMemorySaved? Saved, string? Refused)> SaveAsync(
        long userId, string text, IReadOnlyCollection<string> replaces, CancellationToken cancellationToken)
    {
        var gate = await EnterAsync(userId, cancellationToken);
        try
        {
            var notes = await LoadAsync(userId, cancellationToken);
            var replaced = notes.Where(n => replaces.Contains(n.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            var kept = notes.Except(replaced).ToList();
            if (kept.Any(n => string.Equals(n.Text, text, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, "That is already in the memory file.");
            }

            if (ProtonMemoryFileRules.Full(kept.Select(n => n.Text.Length).ToList(), text.Length) is { } full)
            {
                return (null, full);
            }

            var note = new ProtonMemoryNote(NewId(kept), text, clock.UtcNow);
            await StoreAsync(userId, [.. kept, note], cancellationToken);
            return (new ProtonMemorySaved(note, replaced), null);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Removes the notes named, or all of them. Returns those removed.</summary>
    public async Task<IReadOnlyList<ProtonMemoryNote>> ForgetAsync(long userId, IReadOnlyCollection<string>? ids, CancellationToken cancellationToken)
    {
        var gate = await EnterAsync(userId, cancellationToken);
        try
        {
            var notes = await LoadAsync(userId, cancellationToken);
            var gone = ids is null ? notes.ToList() : notes.Where(n => ids.Contains(n.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            if (gone.Count > 0)
            {
                await StoreAsync(userId, notes.Except(gone).ToList(), cancellationToken);
            }

            return gone;
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<SemaphoreSlim> EnterAsync(long userId, CancellationToken cancellationToken)
    {
        var gate = Locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        return gate;
    }

    private string PathOf(long userId) => Path.Combine(_root.Value, $"{userId}.json");

    private async Task<IReadOnlyList<ProtonMemoryNote>> LoadAsync(long userId, CancellationToken cancellationToken)
    {
        var path = PathOf(userId);
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var stored = await JsonSerializer.DeserializeAsync<Stored>(stream, Json, cancellationToken);
            return stored?.Notes?.Where(n => n is { Id.Length: > 0, Text.Length: > 0 }).ToList() ?? [];
        }
        catch (JsonException exception)
        {
            // an unreadable file is set aside rather than overwritten, and the person starts with an empty one
            var aside = Path.Combine(_root.Value, $"{userId}.unreadable-{clock.UtcNow:yyyyMMddHHmmss}.json");
            File.Move(path, aside, overwrite: true);
            log.LogError(exception, "Proton's memory file for user {UserId} couldn't be read and was set aside.", userId);
            return [];
        }
    }

    private async Task StoreAsync(long userId, IReadOnlyList<ProtonMemoryNote> notes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_root.Value);
        var path = PathOf(userId);
        if (notes.Count == 0)
        {
            File.Delete(path);
            return;
        }

        // written aside and moved in, so the file is never read half-written
        var aside = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(aside, JsonSerializer.SerializeToUtf8Bytes(new Stored(1, notes), Json), cancellationToken);
        File.Move(aside, path, overwrite: true);
    }

    private static string NewId(IReadOnlyList<ProtonMemoryNote> taken)
    {
        const string letters = "abcdefghjkmnpqrstuvwxyz23456789";
        while (true)
        {
            var id = string.Create(4, letters, static (span, set) =>
            {
                for (var i = 0; i < span.Length; i++)
                {
                    span[i] = set[RandomNumberGenerator.GetInt32(set.Length)];
                }
            });
            if (taken.All(n => n.Id != id))
            {
                return id;
            }
        }
    }

    private sealed record Stored(int Version, IReadOnlyList<ProtonMemoryNote>? Notes);
}
