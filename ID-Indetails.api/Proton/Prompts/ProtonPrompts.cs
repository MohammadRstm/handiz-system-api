using System.Security.Cryptography;
using System.Text;

namespace ID_Indetails.api.Proton.Prompts;

/// <summary>
/// Proton's instructions, kept as Markdown files next to this class and compiled into the assembly. The version is a
/// hash of the text, so every usage record shows exactly which prompt produced it.
/// </summary>
public static class ProtonPrompts
{
    /// <summary>Where the prompts name the app: replaced by the product name users know it by.</summary>
    public const string ProductToken = "{product}";

    /// <summary>For the text chat: who Proton is and how it sounds, the company, what it may see, what its money figures mean, how it analyses, how it presents a project's profitability and simulations, a business's risks and spending, Design's labour cost and utilization, how it moves around the app, how it reads files and the discussion with clients, social media and Lead Search, how it proposes changes and messages, and how to answer in writing.</summary>
    public static string Chat { get; } = string.Join("\n\n",
        Read("persona.md"), Read("proton.md"), Read("data.md"), Read("money.md"), Read("analysis.md"), Read("insights.md"), Read("navigation.md"), Read("files.md"),
        Read("social.md"), Read("social-planning.md"), Read("leads.md"), Read("actions.md"), Read("messages.md"), Read("present.md"), Read("chat.md"));

    /// <summary>
    /// For the text chat of someone with more tools than are sent in full: the names of the others and how to load them.
    /// </summary>
    private static readonly string Tools = Read("tools.md");

    /// <summary>For everyone but a super admin: what is closed to them, and how to speak of it.</summary>
    private static readonly string Access = Read("access.md");

    /// <summary>For a super admin, to whom everything is open.</summary>
    public static string FullAccess { get; } = Read("access-full.md");

    public static string ChatVersion { get; } = Version($"{Chat}\n\n{Tools}\n\n{Access}\n\n{FullAccess}");

    /// <summary>The chat prompt with the app's name filled in: the same for everyone, so it stays cached.</summary>
    public static string ChatFor(string productName) => Chat.Replace(ProductToken, productName);

    /// <summary>How to load the tools of <paramref name="list"/> (<see cref="Agent.ProtonToolList"/>): the same for everyone with the same tools.</summary>
    public static string ToolsFor(string list) => Tools.Replace("{tools}", list);

    /// <summary>What is closed to someone, as <see cref="Agent.ProtonAccessNote"/> lists it: the same for everyone with the same access.</summary>
    public static string AccessFor(string closed) => Access.Replace("{access}", closed);

    /// <summary>For summarising a chat's older questions, when it has grown long: what to carry over, and how.</summary>
    public static string Summary { get; } = Read("compaction.md");

    /// <summary>For the second look at an analytical answer: what counts as wrong, and only what the lookups show.</summary>
    public static string SecondLook { get; } = Read("second-look.md");

    /// <summary>For the model that wrote the answer, to rule on what a second look calls wrong.</summary>
    public static string SecondLookRuling { get; } = Read("second-look-ruling.md");

    /// <summary>For the live voice model: when to hand a question to Proton, how to say its answers, and that speech confirms nothing.</summary>
    public static string Voice { get; } = Read("voice-live.md");

    public static string VoiceVersion { get; } = Version(Voice);

    public static string VoiceFor(string productName) => Voice.Replace(ProductToken, productName);

    private static string Read(string file)
    {
        var name = $"{typeof(ProtonPrompts).Namespace}.{file}";
        using var stream = typeof(ProtonPrompts).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Proton prompt {file} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }

    private static string Version(string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
}
