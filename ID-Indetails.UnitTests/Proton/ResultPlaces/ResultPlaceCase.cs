using System.Runtime.CompilerServices;
using System.Text.Json;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// One action's result and the place the app opens for it: <paramref name="Args"/> is the stored request (the tool's
/// own args record, or an anonymous object with the same members), <paramref name="Done"/> what the service did.
/// </summary>
/// <param name="Name">Tells apart two cases of one tool ("delete a meeting", "delete a client").</param>
public sealed record ResultPlaceCase(string Tool, object Args, ProtonActionDone Done, ProtonResultPlace Expected, string? Name = null)
{
    public override string ToString() => Name is null ? Tool : $"{Tool}: {Name}";
}

/// <summary>
/// A domain's or a service's cases, one class per area (DesignResultPlaceCases, SocialResultPlaceCases...), so each
/// area keeps its own file. <see cref="ProtonResultPlaceTests"/> finds every class implementing this, runs each case,
/// and fails while any built action has no case.
/// </summary>
public interface IResultPlaceCases
{
    IEnumerable<ResultPlaceCase> Cases { get; }
}

/// <summary>Helpers for writing cases.</summary>
public static class ResultPlaces
{
    private static readonly Lazy<IReadOnlyDictionary<string, IProtonActionTool>> Tools = new(() =>
        typeof(ProtonCoverage).Assembly.GetTypes()
            .Where(t => typeof(IProtonActionTool).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            // PlaceOf reads nothing, so a tool is made without its services
            .Select(t => (IProtonActionTool)RuntimeHelpers.GetUninitializedObject(t))
            .Where(t => t.Name is not null)
            .ToDictionary(t => t.Name));

    /// <summary>Every action tool of the API, by name.</summary>
    public static IReadOnlyDictionary<string, IProtonActionTool> All => Tools.Value;

    /// <summary>What a service did: a record created or changed, and the records the change is about.</summary>
    public static ProtonActionDone Done(string resultType, long resultId, params ProtonRef[] refs)
        => new("Done.", resultType, resultId, refs);

    public static ProtonRef Project(long id, string domain = "design", string name = "Villa Mounir") => new(ProtonRefType.Project, id, name, domain);

    public static ProtonRef Client(long id, string domain = "design", string name = "Acme") => new(ProtonRefType.Client, id, name, domain);

    public static ProtonRef Person(long id, string? domain = "design", string name = "Sara Haddad") => new(ProtonRefType.Person, id, name, domain);

    /// <summary>The place <paramref name="tool"/> gives for <paramref name="args"/> and <paramref name="done"/>.</summary>
    public static ProtonResultPlace? PlaceOf(string tool, object args, ProtonActionDone done)
        => All[tool].PlaceOf(JsonSerializer.Serialize(args, args.GetType(), ProtonJson.Options), done);
}
