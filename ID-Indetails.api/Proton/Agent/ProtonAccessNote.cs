using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Prompts;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui.Targets;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// What the prompt says about the access of the person asking (25 December 2026): the parts of the app that are closed
/// to them, so Proton never sends them there and never calls them missing. What is open needs no list: the tools name
/// it. Made from their access alone, never from data, so it is the same for everyone with the same access and stays in
/// the cached prefix. A super admin's is one sentence.
/// </summary>
public static class ProtonAccessNote
{
    /// <param name="closed">The tools their access leaves out (<see cref="ProtonToolSession.Closed"/>).</param>
    public static string Write(ProtonToolContext context, ProtonReach reach, IEnumerable<IProtonTool> open, IEnumerable<IProtonTool> closed)
        => context.Access.IsSuperAdmin ? ProtonPrompts.FullAccess : ProtonPrompts.AccessFor(Closed(context, reach, open, closed));

    private static string Closed(ProtonToolContext context, ProtonReach reach, IEnumerable<IProtonTool> open, IEnumerable<IProtonTool> closed)
    {
        var closedPages = reach.ClosedPages.ToHashSet();
        var closedSurfaces = reach.ClosedSurfaces.ToHashSet();
        var whole = new List<string>();
        var pages = new List<string>();
        var searches = new List<string>();
        var windows = new List<string>();
        foreach (var area in ProtonTargets.Areas)
        {
            var shut = area.Pages.Keys.Where(closedPages.Contains).Select(p => Words(ProtonTargets.Name(p))).ToList();
            var shutWindows = area.Surfaces.Keys.Where(closedSurfaces.Contains).ToList();
            var shutSearches = area.Records.Keys.Where(reach.ClosedSearches.Contains).Select(r => Words(ProtonTargets.Name(r))).ToList();
            if (shut.Count + shutWindows.Count + shutSearches.Count == 0)
            {
                continue;
            }

            if (!area.Pages.Keys.Any(reach.Pages.ContainsKey) && !area.Surfaces.Keys.Any(reach.Surfaces.Contains))
            {
                // the one area of two businesses, where the app shows only the first
                whole.Add(area == DesignTargets.Area && !context.Shows(DomainCodes.Execution) ? "Design" : area.Name);
                continue;
            }

            pages.AddRange(shut);
            searches.AddRange(shutSearches);
            // a window on a kind of record they can't open at all goes without saying
            windows.AddRange(shutWindows
                .Where(s => ProtonTargets.Surfaces[s].Record is not { } kind || reach.Records.Contains(kind))
                .Select(s => Words(ProtonTargets.Name(s))));
        }

        var lines = new List<string>();
        Add("Everything in", whole);
        Add("Pages:", pages);
        Add("Looking up by name:", searches);
        Add("Forms and windows:", windows);
        // a business or service area closed to them is named above already
        Add("Every lookup and change about:", ProtonToolList.WhollyClosed(open, closed.Where(t => context.Access.CanSee(ProtonToolList.DomainOf(t)))));
        return lines.Count > 0 ? string.Join("\n", lines) : "- Nothing: every page and window there is opens for them.";

        void Add(string what, IReadOnlyCollection<string> names)
        {
            if (names.Count > 0)
            {
                lines.Add($"- {what} {string.Join(", ", names)}.");
            }
        }
    }

    private static string Words(string name) => name.Replace('_', ' ');
}
