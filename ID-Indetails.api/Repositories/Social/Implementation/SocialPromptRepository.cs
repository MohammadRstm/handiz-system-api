using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Social.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Social.Implementation;

public sealed class SocialPromptRepository(IdIndetailsDbContext db) : ISocialPromptRepository
{
    // a few dozen at most: sorted once loaded, since the row can't be sorted on in SQL
    public async Task<IReadOnlyList<SocialPromptRow>> ListAsync(SocialGenerationKind? kind, CancellationToken cancellationToken = default)
        => [.. (await Rows(db.SocialPrompts.AsNoTracking().Where(p => kind == null || p.Kind == kind)).ToListAsync(cancellationToken))
            .OrderBy(r => r.Prompt.Kind)
            .ThenBy(r => r.Prompt.Name, StringComparer.OrdinalIgnoreCase)];

    public Task<SocialPromptRow?> GetRowAsync(long id, CancellationToken cancellationToken = default)
        => Rows(db.SocialPrompts.AsNoTracking().Where(p => p.Id == id)).SingleOrDefaultAsync(cancellationToken);

    public Task<SocialPrompt?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default)
        => db.SocialPrompts.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<bool> NameTakenAsync(SocialGenerationKind kind, string name, long? exceptId, CancellationToken cancellationToken = default)
        => db.SocialPrompts.AnyAsync(p => p.Kind == kind && p.Name.ToLower() == name.ToLower() && p.Id != exceptId, cancellationToken);

    public void Add(SocialPrompt prompt) => db.SocialPrompts.Add(prompt);

    public void Remove(SocialPrompt prompt) => db.SocialPrompts.Remove(prompt);

    private IQueryable<SocialPromptRow> Rows(IQueryable<SocialPrompt> prompts)
        => from p in prompts
           join user in db.Users.AsNoTracking() on p.CreatedById equals user.Id
           select new SocialPromptRow(p, (user.FirstName + " " + user.LastName).Trim());
}
