using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// What a question's <see cref="ProtonToolSearch"/> looks through: the person's own tools, which are the only ones it
/// loads, and the ones their access leaves out, only to tell a closed thing from one the app doesn't have.
/// </summary>
public sealed class ProtonToolFinder(IReadOnlyList<IProtonTool> open, IReadOnlyList<IProtonTool> closed)
{
    private readonly Lazy<ProtonToolIndex> _open = new(() => new ProtonToolIndex(open));
    private readonly Lazy<ProtonToolIndex> _all = new(() => new ProtonToolIndex([.. open, .. closed]));

    /// <summary>Their own tools for these words, best first.</summary>
    public IReadOnlyList<string> Find(string query, int? limit = null) => _open.Value.Find(query, limit);

    /// <summary>The tools these words are about, when their access includes none of them; none when it includes one.</summary>
    public IReadOnlyList<string> ClosedFor(string query)
    {
        if (closed.Count == 0)
        {
            return [];
        }

        var about = _all.Value.Find(query);
        return about.All(name => closed.Any(t => t.Name == name)) ? about : [];
    }
}
