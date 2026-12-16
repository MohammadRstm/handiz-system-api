using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// A prompt someone wrote for Higgsfield and chose to save, so anyone who makes media can pick it again. It belongs to
/// one recipe. A job made from it keeps its own copy of the text (<see cref="SocialGeneration.Prompt"/>), so editing or
/// deleting it changes nothing already made (docs/social-media.md, "Your own prompt").
/// </summary>
public class SocialPrompt
{
    public long Id { get; set; }

    public SocialGenerationKind Kind { get; set; }

    /// <summary>Unique within its recipe.</summary>
    public string Name { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public long CreatedById { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}
