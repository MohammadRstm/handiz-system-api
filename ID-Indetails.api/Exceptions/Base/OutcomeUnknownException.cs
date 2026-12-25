namespace ID_Indetails.api.Exceptions.Base;

/// <summary>
/// Something was sent to an outside service (an email, a call to a platform that changes something) and no answer came
/// back, so it may or may not have gone through. Whoever calls the service still turns it into their own client-safe
/// error; as that error's inner exception it says the failure can't be reported as "nothing happened".
/// </summary>
public sealed class OutcomeUnknownException(string message, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>Whether <paramref name="exception"/> came of a call whose outcome isn't known.</summary>
    public static bool Caused(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is OutcomeUnknownException)
            {
                return true;
            }
        }

        return false;
    }
}
