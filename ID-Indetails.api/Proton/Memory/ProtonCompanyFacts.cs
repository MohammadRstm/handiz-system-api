using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Common.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Memory;

/// <summary>One standing fact about the company.</summary>
/// <param name="Id">Short, so Proton and the app can name the fact.</param>
/// <param name="Domain">The area it is about, told only to those who see it; null for the whole company.</param>
/// <param name="SavedById">Who saved it, by hand or with Proton's card.</param>
public sealed record ProtonCompanyFact(string Id, string Text, ProtonFactAudience Audience, string? Domain, long SavedById, DateTime SavedAt);

/// <summary>What a save did: the fact kept, and the facts it took the place of.</summary>
public sealed record ProtonCompanyFactSaved(ProtonCompanyFact Fact, IReadOnlyList<ProtonCompanyFact> Replaced);

/// <summary>
/// The company's standing facts that Proton reads (docs/proton.md, "Company facts"): one small JSON file,
/// <c>company-facts.json</c>, beside the memory files in the file storage's own folder, so it lives on the same volume,
/// is in the nightly backup and is never served. <see cref="ProtonCompanyFactRules"/> says what a fact may hold and how
/// many there may be. Written aside and moved in, as the memory files are; one API instance is assumed.
/// </summary>
public sealed class ProtonCompanyFacts(
    IOptions<ProtonOptions> options, IOptions<FileStorageOptions> files, IHostEnvironment environment, IClock clock, ILogger<ProtonCompanyFacts> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    // the memory files' folder: its own when set, or one inside the file storage's root
    private readonly Lazy<string> _root = new(() => Path.GetFullPath(Path.Combine(
        environment.ContentRootPath,
        options.Value.MemoryFile.RootPath is { Length: > 0 } own ? own : Path.Combine(files.Value.RootPath, "proton-memory"))));

    private string FilePath => Path.Combine(_root.Value, "company-facts.json");

    /// <summary>Every fact, oldest first.</summary>
    public async Task<IReadOnlyList<ProtonCompanyFact>> ReadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await LoadAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Adds a fact, taking the place of those named in <paramref name="replaces"/>. The text has already passed
    /// <see cref="ProtonCompanyFactRules.Problem"/>.
    /// </summary>
    /// <returns>What was saved, or why it can't be: a fact replaced is gone, the same fact is there, or the list is full.</returns>
    public async Task<(ProtonCompanyFactSaved? Saved, string? Refused)> SaveAsync(
        string text, ProtonFactAudience audience, string? domain, IReadOnlyCollection<string> replaces, long savedById, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var facts = await LoadAsync(cancellationToken);
            var replaced = facts.Where(f => replaces.Contains(f.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            if (replaced.Count < replaces.Count)
            {
                return (null, "A fact it was to replace is no longer there.");
            }

            var kept = facts.Except(replaced).ToList();
            if (kept.Any(f => string.Equals(f.Text, text, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, "That fact is already kept.");
            }

            if (ProtonCompanyFactRules.Full(kept.Select(f => f.Text.Length).ToList(), text.Length) is { } full)
            {
                return (null, full);
            }

            var fact = new ProtonCompanyFact(NewId(kept), text, audience, domain, savedById, clock.UtcNow);
            await StoreAsync([.. kept, fact], cancellationToken);
            return (new ProtonCompanyFactSaved(fact, replaced), null);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Removes one fact; null when it isn't there.</summary>
    public async Task<ProtonCompanyFact?> ForgetAsync(string id, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var facts = await LoadAsync(cancellationToken);
            var gone = facts.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
            if (gone is not null)
            {
                await StoreAsync(facts.Where(f => f != gone).ToList(), cancellationToken);
            }

            return gone;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<ProtonCompanyFact>> LoadAsync(CancellationToken cancellationToken)
    {
        var path = FilePath;
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var stored = await JsonSerializer.DeserializeAsync<Stored>(stream, Json, cancellationToken);
            return stored?.Facts?.Where(f => f is { Id.Length: > 0, Text.Length: > 0 }).ToList() ?? [];
        }
        catch (JsonException exception)
        {
            // an unreadable file is set aside rather than overwritten, and the company starts with no facts
            var aside = Path.Combine(_root.Value, $"company-facts.unreadable-{clock.UtcNow:yyyyMMddHHmmss}.json");
            File.Move(path, aside, overwrite: true);
            log.LogError(exception, "Proton's company facts couldn't be read and were set aside.");
            return [];
        }
    }

    private async Task StoreAsync(IReadOnlyList<ProtonCompanyFact> facts, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_root.Value);
        var path = FilePath;
        if (facts.Count == 0)
        {
            File.Delete(path);
            return;
        }

        // written aside and moved in, so the file is never read half-written
        var aside = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(aside, JsonSerializer.SerializeToUtf8Bytes(new Stored(1, facts), Json), cancellationToken);
        File.Move(aside, path, overwrite: true);
    }

    private static string NewId(IReadOnlyList<ProtonCompanyFact> taken)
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
            if (taken.All(f => f.Id != id))
            {
                return id;
            }
        }
    }

    private sealed record Stored(int Version, IReadOnlyList<ProtonCompanyFact>? Facts);
}
