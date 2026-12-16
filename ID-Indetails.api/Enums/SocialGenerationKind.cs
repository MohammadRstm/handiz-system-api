namespace ID_Indetails.api.Enums;

/// <summary>What Higgsfield is asked to make from library pictures (docs/social-media.md, "Made with Higgsfield"). Stored as snake_case.</summary>
public enum SocialGenerationKind
{
    /// <summary>A short video of one picture, the camera moving through it.</summary>
    Animate,

    /// <summary>A short video that moves from one picture to another: a render to the photo of the built house.</summary>
    Transition,

    /// <summary>The same picture in another light: golden hour, dusk, night, an overcast day, rain.</summary>
    Relight,

    /// <summary>The same room, lightly furnished.</summary>
    Stage,
}
