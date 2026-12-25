namespace ID_Indetails.api.Exceptions.Base;

/// <summary>
/// A change made in several steps was refused after some of them were saved. It reaches the client as the refusal that
/// stopped it (same type and code), its message starting with what was made.
/// </summary>
/// <param name="cause">The refusal of the step that failed.</param>
/// <param name="done">What was made before it, as a sentence for the user.</param>
public sealed class PartlyDoneException(AppException cause, string done)
    : AppException(cause.Type, cause.Code, $"{done} {cause.Message}", cause.Errors, cause);
