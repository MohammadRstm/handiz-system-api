using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Boqs.Abstraction;

/// <summary>A BOQ in a list: its deliveries, and how many lines it has.</summary>
public sealed record BoqListRow(Boq Boq, int LineCount);

/// <summary>
/// What the project's agreed BOQs add up to: the client BOQ's work total and permits (0 when none is agreed), each agreed
/// VO's work total, and the agreed VOs' permits.
/// </summary>
public sealed record AgreedBoqs(bool ClientAgreed, decimal ClientTotal, IReadOnlyList<decimal> VoTotals, decimal ClientPermits, decimal VoPermits);

/// <summary>A client BOQ or VO still a draft that was sent to the client, with when it was first and last sent (UTC).</summary>
public sealed record SentDraftRow(long Id, long ProjectId, BoqKind Kind, string? Number, string Title, decimal TotalUsd, decimal PermitsUsd,
    DateTime FirstSentAt, DateTime LastSentAt);

public interface IBoqRepository
{
    /// <summary>Execution's active client sites, by title. Not tracked.</summary>
    Task<IReadOnlyList<Project>> AuthorSitesAsync(CancellationToken cancellationToken = default);

    /// <summary>The project's live BOQs, newest first, not tracked, with their deliveries.</summary>
    Task<IReadOnlyList<BoqListRow>> ListAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>A live BOQ, not tracked, with its project, lines and deliveries.</summary>
    Task<Boq?> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>A live BOQ, tracked, with its lines and deliveries. Call after locking the project.</summary>
    Task<Boq?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>What the project's live, agreed BOQs add up to. Call after locking the project.</summary>
    Task<AgreedBoqs> AgreedAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>Takes the year's next number for the prefix. Call inside a transaction: the sequence row stays locked until it ends.</summary>
    Task<int> NextSequenceAsync(string prefix, int year, CancellationToken cancellationToken = default);

    /// <summary>Names of the given users, for "by" and "sent by".</summary>
    Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default);

    /// <summary>The projects' live client BOQs and VOs that are still drafts and were sent at least once. Not tracked.</summary>
    Task<IReadOnlyList<SentDraftRow>> SentDraftsAsync(IReadOnlyCollection<long> projectIds, CancellationToken cancellationToken = default);

    /// <summary>Which of the projects have their client BOQ agreed.</summary>
    Task<IReadOnlySet<long>> ClientAgreedAsync(IReadOnlyCollection<long> projectIds, CancellationToken cancellationToken = default);

    void Add(Boq boq);

    void AddDelivery(BoqDelivery delivery);
}
