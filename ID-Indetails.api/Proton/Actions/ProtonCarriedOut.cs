using System.Runtime.ExceptionServices;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>
/// How carrying a claimed change out ended (<see cref="ProtonToolbox.CarryOutAsync"/>): what was done, or why it wasn't,
/// wasn't wholly, or can't be told. Known here before any answer about it is written, and whatever becomes of that answer.
/// </summary>
/// <param name="Message">What the service said it did, or what the user is told of the failure.</param>
/// <param name="Done">Set only when it was wholly done.</param>
/// <param name="Session">The tools it ran with, to open where its result shows.</param>
internal sealed record ProtonCarriedOut(
    ProtonActionOutcome Outcome, string Message, ProtonActionDone? Done, ProtonToolSession? Session, Exception? Failure = null)
{
    public ProtonActionStatus Status => Done is null ? ProtonActionStatus.Failed : ProtonActionStatus.Succeeded;

    /// <summary>
    /// The error a failed confirmation answers with: the refusal itself, or, when it isn't known whether the change went
    /// through, only that. The cause is in the log.
    /// </summary>
    public Exception ToThrow()
    {
        if (Outcome == ProtonActionOutcome.Uncertain)
        {
            return new ConflictException(ErrorCodes.ProtonActionUncertain, Message);
        }

        ExceptionDispatchInfo.Throw(Failure!);
        return Failure!;
    }
}
