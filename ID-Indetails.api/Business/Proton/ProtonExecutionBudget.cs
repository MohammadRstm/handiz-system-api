namespace ID_Indetails.api.Business.Proton;

/// <summary>What a question may use at one stage.</summary>
/// <param name="ToolCalls">Lookups it may run. Arithmetic has a limit of its own, and what goes under the answer (buttons, charts) has none.</param>
/// <param name="ModelCalls">Calls to the model, the one that writes the answer included.</param>
/// <param name="HeavyToolCalls">Of the lookups, the larger analyses (every project's money, a whole period's work).</param>
/// <param name="FileReads">Project files read.</param>
/// <param name="Time">The whole question, the answer included.</param>
public sealed record ProtonStageLimits(int ToolCalls, int ModelCalls, int HeavyToolCalls, int FileReads, TimeSpan Time);

/// <summary>Every question starts as an ordinary one; one that needs more, and is getting somewhere, becomes an investigation.</summary>
public enum ProtonBudgetStage
{
    Ordinary,
    Investigation,
}

/// <summary>Why a question's lookups ended, or (the first four) why its budget grew.</summary>
public enum ProtonStop
{
    ToolCalls,
    ModelCalls,
    HeavyToolCalls,
    Time,

    /// <summary>It has cost what a question may hold of the month's budget.</summary>
    Cost,

    /// <summary>Two rounds of lookups in a row brought nothing new.</summary>
    NoProgress,

    /// <summary>A model call failed or went silent after something had been found.</summary>
    ModelCallFailed,

    /// <summary>The model ended its turn without writing anything.</summary>
    EmptyReply,

    /// <summary>It has worked out as many sums as a question gets.</summary>
    Calculations,
}

/// <summary>When a question became an investigation, and what it had run out of.</summary>
public sealed record ProtonEscalation(ProtonStop Reason, int Lookups, int ModelCall, TimeSpan At);

/// <summary>
/// How far one question may go. It starts with the ordinary limits and grows to the investigation's once, only when the
/// model asks for work past an ordinary limit and its lookups are still finding something new: what the question says
/// ("investigate", "in depth") plays no part. Both stages keep room for the answer: the last model call, and the last
/// part of the time, are for writing it. No clock and no I/O: the caller says how long the question has taken.
/// </summary>
public sealed class ProtonExecutionBudget
{
    /// <summary>Rounds of lookups in a row with nothing new before a question counts as going in circles.</summary>
    public const int IdleRoundsAllowed = 2;

    private readonly ProtonStageLimits _ordinary;
    private readonly ProtonStageLimits? _investigation;
    private readonly TimeSpan _answerReserve;
    private readonly int _maxCalculations;
    private readonly HashSet<string> _found = new(StringComparer.Ordinal);

    private bool _lookedThisRound;
    private bool _foundThisRound;
    private int _idleRounds;
    private bool _offeredOnlySums;
    private bool _wantedMoreThanSums;

    private ProtonExecutionBudget(ProtonStageLimits ordinary, ProtonStageLimits? investigation, TimeSpan answerReserve, decimal maxCost, int maxCalculations, bool forChat)
        => (_ordinary, _investigation, _answerReserve, MaxCost, _maxCalculations, ForChat) =
            (ordinary, investigation, answerReserve, maxCost, maxCalculations, forChat);

    /// <summary>A question someone asked.</summary>
    /// <param name="ordinary">What every question starts with.</param>
    /// <param name="investigation">What it may grow to; null when it may not. Never less than the ordinary limits.</param>
    /// <param name="answerReserve">Time kept for writing the answer; at most a third of the question's time.</param>
    /// <param name="maxCost">An investigation stops looking once it has cost this much, in USD; 0 for no such limit.</param>
    /// <param name="maxCalculations">Sums it may work out, at either stage: enough for any answer, and an end to a loop.</param>
    public static ProtonExecutionBudget ForQuestion(
        ProtonStageLimits ordinary, ProtonStageLimits? investigation, TimeSpan answerReserve, decimal maxCost, int maxCalculations)
        => new(ordinary, investigation is null ? null : AtLeast(investigation, ordinary), answerReserve, maxCost, maxCalculations, forChat: true);

    /// <summary>
    /// A question the server asks in the background, with limits of its own: they never grow, and one that runs out of
    /// time fails, so the run it belongs to can say so.
    /// </summary>
    public static ProtonExecutionBudget Fixed(ProtonStageLimits limits, int maxCalculations)
        => new(limits, null, TimeSpan.Zero, 0, maxCalculations, forChat: false);

    /// <summary>Someone is waiting for the answer: a failure part-way is told as a partial answer.</summary>
    public bool ForChat { get; }

    public ProtonBudgetStage Stage { get; private set; }

    public ProtonStageLimits Limits => Stage == ProtonBudgetStage.Investigation ? _investigation! : _ordinary;

    public ProtonEscalation? Escalation { get; private set; }

    /// <summary>Lookups run so far; the ones refused at a limit don't count.</summary>
    public int Lookups { get; private set; }

    /// <summary>Sums worked out so far. They read no data, so they are neither lookups nor a sign of getting somewhere.</summary>
    public int Calculations { get; private set; }

    public int MaxCalculations => _maxCalculations;

    /// <summary>Lookups that asked for exactly what an earlier one had already found.</summary>
    public int Repeated { get; private set; }

    /// <summary>A lookup has found something, so there is something to answer from.</summary>
    public bool Learnt => _found.Count > 0;

    /// <summary>Lookups that found something, each different call counted once.</summary>
    public int Found => _found.Count;

    public bool Stalled => _idleRounds >= IdleRoundsAllowed;

    /// <summary>What the question has cost so far, in USD.</summary>
    public decimal Cost { get; set; }

    /// <summary>An investigation stops looking once it has cost this much, in USD; 0 for no such limit. Raised with the question's hold on the budget.</summary>
    public decimal MaxCost { get; set; }

    /// <summary>How long the question may take from its start: an investigation's time while it could still become one.</summary>
    public TimeSpan EndsAt => (CanGrow ? _investigation! : Limits).Time;

    /// <summary>When its lookups end, so the answer can still be written; null while nothing has been found to answer from.</summary>
    public TimeSpan? LookupsEndAt => ForChat && Learnt ? LookupTime((CanGrow ? _investigation! : Limits).Time) : null;

    /// <summary>
    /// Every lookup it gets is used and it can't grow, while sums over what was found may still run: the figures are
    /// there, and an answer mustn't work them out in its head because reading them took every lookup. Asking for one more
    /// lookup all the same ends it.
    /// </summary>
    public bool OnlySumsLeft => ForChat && Learnt && !Stalled && !TooCostly && !_wantedMoreThanSums
        && Lookups >= Limits.ToolCalls && !CanGrow && Calculations < _maxCalculations;

    private bool TooCostly => MaxCost > 0 && Cost >= MaxCost;

    private bool CanGrow => _investigation is not null && Stage == ProtonBudgetStage.Ordinary && Learnt && !Stalled && !TooCostly;

    /// <summary>
    /// Asked before a model call: why it can only write the answer, or null when it may still look things up. At an
    /// ordinary limit a question that could grow keeps its tools: asking for more is what grows it, and answering ends it.
    /// </summary>
    /// <param name="modelCall">The call's number, from 1.</param>
    public ProtonStop? StopBefore(int modelCall, TimeSpan elapsed)
    {
        if (PastLookups(elapsed) && !Grow(ProtonStop.Time, modelCall, elapsed))
        {
            return ProtonStop.Time;
        }

        if (modelCall > Limits.ModelCalls || (modelCall == Limits.ModelCalls && !CanGrow))
        {
            return ProtonStop.ModelCalls;
        }

        _offeredOnlySums = OnlySumsLeft;
        if (Lookups >= Limits.ToolCalls && !CanGrow && !_offeredOnlySums)
        {
            return ProtonStop.ToolCalls;
        }

        return Stage != ProtonBudgetStage.Investigation ? null
            : Stalled ? ProtonStop.NoProgress
            : TooCostly ? ProtonStop.Cost
            : null;
    }

    /// <summary>
    /// Asked before each lookup the model wants: null when it may run (and is counted), or the limit it is refused for.
    /// A larger analysis past its limit is let through here: the toolbox refuses it, by the limit of the stage.
    /// </summary>
    public ProtonStop? Admit(bool heavy, int heavyCalls, int modelCall, TimeSpan elapsed)
    {
        if (PastLookups(elapsed) && !Grow(ProtonStop.Time, modelCall, elapsed))
        {
            return ProtonStop.Time;
        }

        // looked at again after growing: an investigation may be set to allow no more than an ordinary question
        if (modelCall >= Limits.ModelCalls && (!Grow(ProtonStop.ModelCalls, modelCall, elapsed) || modelCall >= Limits.ModelCalls))
        {
            return ProtonStop.ModelCalls;
        }

        if (Lookups >= Limits.ToolCalls && (!Grow(ProtonStop.ToolCalls, modelCall, elapsed) || Lookups >= Limits.ToolCalls))
        {
            _wantedMoreThanSums |= _offeredOnlySums;
            return ProtonStop.ToolCalls;
        }

        if (heavy && heavyCalls >= Limits.HeavyToolCalls)
        {
            Grow(ProtonStop.HeavyToolCalls, modelCall, elapsed);
        }

        Lookups++;
        return null;
    }

    /// <summary>
    /// Asked before each sum the model wants worked out: null when it may run (and is counted). It uses no lookup, but it
    /// takes model calls and time like anything else, and past its own limit it is refused.
    /// </summary>
    public ProtonStop? AdmitCalculation(int modelCall, TimeSpan elapsed)
    {
        if (PastLookups(elapsed) && !Grow(ProtonStop.Time, modelCall, elapsed))
        {
            return ProtonStop.Time;
        }

        if (modelCall >= Limits.ModelCalls && (!Grow(ProtonStop.ModelCalls, modelCall, elapsed) || modelCall >= Limits.ModelCalls))
        {
            return ProtonStop.ModelCalls;
        }

        if (Calculations >= _maxCalculations)
        {
            return ProtonStop.Calculations;
        }

        Calculations++;
        return null;
    }

    /// <summary>A lookup's outcome. The same call answered twice is nothing new.</summary>
    public void Record(string tool, string input, bool ok)
    {
        _lookedThisRound = true;
        if (!ok)
        {
            return;
        }

        if (_found.Add($"{tool} {input}"))
        {
            _foundThisRound = true;
        }
        else
        {
            Repeated++;
        }
    }

    /// <summary>The lookups one model call asked for are done. A round that only added buttons changes nothing.</summary>
    public void EndRound()
    {
        if (_lookedThisRound)
        {
            _idleRounds = _foundThisRound ? 0 : _idleRounds + 1;
        }

        _lookedThisRound = _foundThisRound = false;
    }

    /// <summary>The time for lookups is over at the present stage.</summary>
    public bool PastLookups(TimeSpan elapsed) => ForChat && Learnt && elapsed >= LookupTime(Limits.Time);

    private TimeSpan LookupTime(TimeSpan whole) => whole - (_answerReserve < whole / 3 ? _answerReserve : whole / 3);

    private bool Grow(ProtonStop reason, int modelCall, TimeSpan elapsed)
    {
        if (!CanGrow || (reason == ProtonStop.Time && elapsed >= LookupTime(_investigation!.Time)))
        {
            return false;
        }

        Stage = ProtonBudgetStage.Investigation;
        Escalation = new ProtonEscalation(reason, Lookups, modelCall, elapsed);
        return true;
    }

    private static ProtonStageLimits AtLeast(ProtonStageLimits limits, ProtonStageLimits floor) => new(
        Math.Max(limits.ToolCalls, floor.ToolCalls),
        Math.Max(limits.ModelCalls, floor.ModelCalls),
        Math.Max(limits.HeavyToolCalls, floor.HeavyToolCalls),
        Math.Max(limits.FileReads, floor.FileReads),
        limits.Time > floor.Time ? limits.Time : floor.Time);
}
