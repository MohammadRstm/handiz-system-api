using ID_Indetails.api.Business.Proton;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>The model a call goes to, how hard it thinks, and what its tokens cost.</summary>
internal sealed record ProtonModelSetting(string Model, string Effort, ProtonTokenPrices Prices);

/// <summary>When a question turned out to be analysis, and what became of that.</summary>
/// <param name="Started">The analysis model took over; false when the budget had no room for it.</param>
internal sealed record ProtonModelSwitch(ProtonAnalysisReason Reason, bool Started, int Found, int ModelCall, TimeSpan At);

/// <summary>
/// Which model a question's next call goes to. It starts with the everyday model and goes on with the analysis model
/// once, as soon as it shows to be analysis (<see cref="ProtonAnalysisRules"/>): with the same instructions, tools and
/// messages, so nothing is looked up twice, and the reasoning so far carries over where the new model can read it. A
/// switch adds no model call: it only changes who gets the next one. Should the analysis model fail, the everyday one
/// carries on, and the question stays with it.
/// </summary>
/// <param name="analysis">Null when the question may not use one.</param>
/// <param name="hold">Makes room in the budget for the analysis model; false when there is none.</param>
internal sealed class ProtonModelPicker(
    ProtonModelSetting everyday, ProtonModelSetting? analysis, int afterLookups, Func<CancellationToken, Task<bool>> hold)
{
    private readonly ProtonModelSetting _everyday = everyday;

    public ProtonModelSetting Current { get; private set; } = everyday;

    /// <summary>Null while nothing called for the analysis model.</summary>
    public ProtonModelSwitch? Switch { get; private set; }

    /// <summary>The analysis model failed, so the everyday one finished the question.</summary>
    public bool FellBack { get; private set; }

    public bool OnAnalysis => analysis is not null && ReferenceEquals(Current, analysis);

    /// <summary>
    /// The question was analysis by what it did itself, so one asked right after it may start with the analysis model.
    /// One that only followed on doesn't count: a chat goes back to the everyday model as soon as it stops analysing.
    /// </summary>
    public bool Analysed { get; private set; }

    /// <summary>Asked before each model call, with what the question has shown so far.</summary>
    /// <param name="followsOn">The chat's last question was analysis a moment ago.</param>
    /// <returns>Whether the analysis model takes over with this call.</returns>
    public async Task<bool> ConsiderAsync(bool followsOn, bool analysed, int found, int modelCall, TimeSpan elapsed, CancellationToken cancellationToken)
    {
        if (analysis is null)
        {
            return false;
        }

        var shown = ProtonAnalysisRules.ReasonFor(analysed, found, afterLookups);
        Analysed |= shown is not null;
        if (Switch is not null || (shown ?? (followsOn ? ProtonAnalysisReason.FollowUp : null)) is not { } reason)
        {
            return false;
        }

        var started = await hold(cancellationToken);
        Switch = new ProtonModelSwitch(reason, started, found, modelCall, elapsed);
        if (started)
        {
            Current = analysis;
        }

        return started;
    }

    public void FallBack() => (Current, FellBack) = (_everyday, true);
}
