using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Proton.Implementation;

public sealed class ProtonUsageRepository(IdIndetailsDbContext db) : IProtonUsageRepository
{
    public void Add(ProtonUsage usage) => db.ProtonUsage.Add(usage);

    public void Add(ProtonBudgetTopUp topUp) => db.ProtonBudgetTopUps.Add(topUp);

    public Task<ProtonUsage?> FindAsync(long id, CancellationToken cancellationToken = default)
        => db.ProtonUsage.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public async Task<decimal> SpentAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
        => await db.ProtonUsage
            .Where(u => u.OccurredAt >= fromUtc && u.OccurredAt < toUtc)
            .SumAsync(u => (decimal?)u.CostUsd, cancellationToken) ?? 0m;

    public Task<int> SuggestionsAsync(long userId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
        => db.ProtonUsage.CountAsync(u => u.UserId == userId && u.Channel == ProtonChannel.Suggestion && u.OccurredAt >= fromUtc && u.OccurredAt < toUtc, cancellationToken);

    public Task<int> QuestionsAsync(long userId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
        => db.ProtonUsage.CountAsync(u => u.UserId == userId && u.OccurredAt >= fromUtc && u.OccurredAt < toUtc && u.ToolCalls > 0, cancellationToken);

    public async Task<decimal> TopUpTotalAsync(DateOnly month, CancellationToken cancellationToken = default)
        => await db.ProtonBudgetTopUps.Where(t => t.Month == month).SumAsync(t => (decimal?)t.AmountUsd, cancellationToken) ?? 0m;

    public async Task<IReadOnlyList<ProtonTopUpRow>> TopUpsAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        var rows = await db.ProtonBudgetTopUps.AsNoTracking()
            .Where(t => t.Month == month)
            .OrderBy(t => t.AddedAt)
            .Select(t => new { t.Id, t.AmountUsd, t.Note, t.AddedBy.FirstName, t.AddedBy.LastName, t.AddedBy.Email, t.AddedAt })
            .ToListAsync(cancellationToken);
        return rows.Select(t => new ProtonTopUpRow(t.Id, t.AmountUsd, t.Note, PersonName.Of(t.FirstName, t.LastName, t.Email), t.AddedAt)).ToList();
    }

    public async Task<IReadOnlyList<ProtonTurnRow>> TurnsAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
        => await db.ProtonUsage.AsNoTracking()
            .Where(u => u.OccurredAt >= fromUtc && u.OccurredAt < toUtc && u.VoiceSeconds == null)
            .OrderBy(u => u.OccurredAt)
            .Select(u => new ProtonTurnRow(u.UserId, u.User.DomainCode, u.ConversationId, u.OccurredAt, u.CostUsd, u.Tools))
            .ToListAsync(cancellationToken);

    public async Task<ProtonVoiceTotals> VoiceAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var voice = db.ProtonUsage.AsNoTracking()
            .Where(u => u.OccurredAt >= fromUtc && u.OccurredAt < toUtc && u.VoiceSeconds != null);
        var totals = await voice
            .GroupBy(_ => 1)
            .Select(g => new
            {
                // a session belongs to its conversation; a voice note is written out before it is asked in one
                Sessions = g.Count(u => u.ConversationId != Guid.Empty),
                Notes = g.Count(u => u.ConversationId == Guid.Empty),
                Seconds = g.Sum(u => u.VoiceSeconds ?? 0),
                Cost = g.Sum(u => u.CostUsd),
                Estimated = g.Count(u => u.Outcome == Enums.ProtonOutcome.Failed),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return totals is null ? new ProtonVoiceTotals(0, 0, 0m, 0, 0) : new ProtonVoiceTotals(totals.Sessions, totals.Seconds, totals.Cost, totals.Estimated, totals.Notes);
    }

    public async Task<IReadOnlyList<ProtonUserUsage>> ByUserAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await db.ProtonUsage.AsNoTracking()
            .Where(u => u.OccurredAt >= fromUtc && u.OccurredAt < toUtc)
            .GroupBy(u => u.UserId)
            .Select(g => new
            {
                UserId = g.Key,
                Questions = g.Count(u => u.VoiceSeconds == null),
                Cost = g.Sum(u => u.CostUsd),
                Tokens = g.Sum(u => u.InputTokens + u.OutputTokens + u.CacheReadTokens + u.CacheWriteTokens),
            })
            .ToListAsync(cancellationToken);

        var ids = rows.Select(r => r.UserId).ToList();
        var names = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email })
            .ToDictionaryAsync(u => u.Id, u => PersonName.Of(u.FirstName, u.LastName, u.Email), cancellationToken);

        return rows
            .Select(r => new ProtonUserUsage(r.UserId, names.GetValueOrDefault(r.UserId, "Unknown"), r.Questions, r.Cost, r.Tokens))
            .OrderByDescending(r => r.CostUsd)
            .ToList();
    }
}
