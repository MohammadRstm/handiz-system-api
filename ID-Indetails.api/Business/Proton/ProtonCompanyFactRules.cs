using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// What a company fact may say and who it is told to (roadmap item 7, 15 December 2026): standing facts about the
/// company that hold for everyone (how it works, its policies, the rates the owner states, a client's habits), set by
/// those who manage the company's settings and read with every question of those they are for. Like a memory note, a
/// fact is background and never an order: it can't hold a secret, anyone's pay, or anything that would change when
/// Proton asks before acting. The list is kept small, because every question reads it.
/// </summary>
public static class ProtonCompanyFactRules
{
    public const int MaxFactLength = 280;

    public const int MaxFacts = 40;

    /// <summary>All the facts together: about 1,500 tokens read with every question at most.</summary>
    public const int MaxChars = 6_000;

    /// <summary>Why <paramref name="fact"/> (already tidied) can't be kept, in words for the person or the model; null when it can.</summary>
    public static string? Problem(string fact)
    {
        if (fact.Length == 0 || fact.Length > MaxFactLength)
        {
            return $"A company fact is 1 to {MaxFactLength} characters: one fact, said shortly.";
        }

        if (ProtonMemoryFileRules.HoldsSecret(fact))
        {
            return "Passwords, codes, keys and bank or card details are never kept as a company fact.";
        }

        if (ProtonMemoryFileRules.HoldsPay(fact))
        {
            return "Nobody's pay is kept as a company fact: Proton never reads or tells anyone's pay.";
        }

        return ProtonMemoryFileRules.HoldsOrder(fact)
            ? "A company fact says how the company works. It can't say when Proton acts without asking, or change what needs someone's yes."
            : null;
    }

    /// <summary>Why the list can't take one more fact of <paramref name="length"/> characters; null when it can.</summary>
    /// <param name="kept">The lengths of the facts that stay (those being replaced left out).</param>
    public static string? Full(IReadOnlyCollection<int> kept, int length)
    {
        if (kept.Count >= MaxFacts)
        {
            return $"Proton keeps at most {MaxFacts} company facts, and has them all. Replace one that is out of date, or remove one.";
        }

        return kept.Sum() + length > MaxChars
            ? $"Proton keeps at most {MaxChars:N0} characters of company facts, and is full. Replace one that is out of date, or remove one."
            : null;
    }

    /// <summary>
    /// Whether someone is told a fact: a fact on one area only to those who see it, a money fact only to those who see
    /// the money. Those who manage the settings see every fact to manage it, which isn't this.
    /// </summary>
    public static bool IsFor(ProtonFactAudience audience, string? domain, bool seesMoney, Func<string, bool> seesDomain)
        => (domain is null || seesDomain(domain)) && (audience == ProtonFactAudience.Everyone || seesMoney);

    /// <summary>Who a fact is told to, in words for a card or a list.</summary>
    public static string Describe(ProtonFactAudience audience, string? domainName)
        => (audience == ProtonFactAudience.Money ? "Only those who see the money" : "Everyone who uses Proton")
           + (domainName is null ? "" : $", in {domainName}");
}
