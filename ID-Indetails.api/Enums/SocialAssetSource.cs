namespace ID_Indetails.api.Enums;

/// <summary>Where a library item came from. Stored as snake_case.</summary>
public enum SocialAssetSource
{
    /// <summary>Uploaded from someone's device.</summary>
    Upload,

    /// <summary>Brought in from a published website project's pictures.</summary>
    Website,

    /// <summary>Brought in from a Design project's files, by someone who may open them.</summary>
    Project,

    /// <summary>Made by Higgsfield from library pictures (<see cref="Models.SocialGeneration"/>). Its source ref is the generation's id.</summary>
    Generated,
}
