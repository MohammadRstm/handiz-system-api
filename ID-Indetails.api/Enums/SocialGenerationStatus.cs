namespace ID_Indetails.api.Enums;

/// <summary>Where a Higgsfield job stands. Stored as snake_case.</summary>
public enum SocialGenerationStatus
{
    /// <summary>Waiting to be sent to Higgsfield.</summary>
    Queued,

    /// <summary>Higgsfield is making it.</summary>
    Running,

    /// <summary>Made, and in the library.</summary>
    Done,

    /// <summary>It couldn't be made. Nothing was charged unless Higgsfield took too long.</summary>
    Failed,

    /// <summary>Higgsfield's moderation refused the pictures or the result. Nothing was charged.</summary>
    Refused,
}
