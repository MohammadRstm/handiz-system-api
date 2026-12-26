using System.Text.Json;
using Anthropic.Models.Messages;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Conversation;

/// <summary>The model's own summary of a chat's older questions, as one signed block from the provider that stands in their place.</summary>
/// <param name="Block">Sent back exactly as it came, first in the chat. Never shown to anyone: it can hold any figure the chat did.</param>
/// <param name="Questions">How many questions it covers, counted from the oldest message the chat held when it was asked for.</param>
/// <param name="At">When it was written (UTC).</param>
public sealed record ProtonSummary(ContentBlockParam Block, int Questions, DateTime At);

/// <summary>What looking after a chat between questions came to.</summary>
/// <param name="ChatTokens">The chat's own size, without Proton's instructions and tools.</param>
/// <param name="Summary">Set when the chat had grown past its limit and its older part was summarised.</param>
public sealed record ProtonUpkeep(int ChatTokens, ProtonSummary? Summary);

/// <summary>A chat as it stood at one moment, to work on while it may go on.</summary>
/// <param name="Lengths">How long each question's messages are, oldest first (<see cref="ProtonContextRules.QuestionsToKeep"/>).</param>
public sealed record ProtonChatSnapshot(IReadOnlyList<MessageParam> Messages, IReadOnlyList<int> Starts, IReadOnlyList<int> Lengths)
{
    /// <summary>The messages of the oldest <paramref name="questions"/>, with the summary before them if there is one.</summary>
    public IReadOnlyList<MessageParam> UpTo(int questions) => questions < Starts.Count ? [.. Messages.Take(Starts[questions])] : Messages;
}

/// <summary>
/// One chat with Proton, held in memory on the server for its owner only. The message list is exactly what was sent
/// to the model and only grows, so the model's earlier reasoning stays valid when replayed; the one thing that shortens
/// it is a summary of its older questions, which the provider signs and which keeps the later ones valid.
/// </summary>
public sealed class ProtonConversation(Guid id, long userId, string accessFingerprint)
{
    private int _busy;

    public Guid Id => id;

    public long UserId => userId;

    /// <summary>The user's role, permissions and domains when the chat began: a change ends the chat.</summary>
    public string AccessFingerprint => accessFingerprint;

    private readonly List<MessageParam> _messages = [];

    /// <summary>Where each question's messages begin and how long they are, oldest first. A chat is only ever cut between questions.</summary>
    private readonly List<(int Start, int Length)> _questions = [];

    /// <summary>What the model gets again with each question: the summary of the older ones, if there is one, and every message since.</summary>
    public IReadOnlyList<MessageParam> Messages => _messages;

    /// <summary>Adds an answered question: everything it sent and got back.</summary>
    public void Add(IReadOnlyList<MessageParam> question)
    {
        _questions.Add((_messages.Count, question.Sum(m => LengthOf(m.RawData["content"]))));
        _messages.AddRange(question);
    }

    /// <summary>
    /// The chat's own size in tokens when it was last measured, without Proton's instructions and tools. Zero for a new
    /// chat and for one just summarised, until its next answer.
    /// </summary>
    public int ChatTokens { get; private set; }

    /// <summary>Stands for the chat's older questions; null while every question is still there word for word.</summary>
    public ProtonSummary? Summary { get; private set; }

    /// <summary>How many of its questions the summary stands for.</summary>
    public int SummarisedQuestions { get; private set; }

    /// <summary>
    /// The measuring, and when it is due the summarising, that goes on in the background after an answer. Read and
    /// set only while a question holds the chat (<see cref="TryBegin"/>).
    /// </summary>
    public Task<ProtonUpkeep?>? Upkeep { get; set; }

    /// <summary>When the analysis model last answered a question that was analysis; null once a question after it wasn't.</summary>
    public DateTime? AnalysedAt { get; set; }

    /// <summary>
    /// What a second look corrected in the last answer. The model's own message keeps the words it wrote, so the next
    /// question tells it what the user was shown instead.
    /// </summary>
    public IReadOnlyList<ProtonCorrection> Corrected { get; set; } = [];

    public ProtonChatSnapshot Snapshot() => new([.. _messages], [.. _questions.Select(q => q.Start)], [.. _questions.Select(q => q.Length)]);

    /// <summary>
    /// Takes in what the background work came to, once it is done: the summary replaces the questions it covers, and
    /// those asked since stay as they are, right after it. Nothing happens while it still runs.
    /// </summary>
    /// <returns>Whether a summary took the older questions' place.</returns>
    public bool TakeUpkeep()
    {
        if (Upkeep is not { IsCompleted: true } done)
        {
            return false;
        }

        Upkeep = null;
        if (!done.IsCompletedSuccessfully || done.Result is not { } upkeep)
        {
            return false;
        }

        ChatTokens = upkeep.ChatTokens;
        if (upkeep.Summary is not { } summary)
        {
            return false;
        }

        var kept = _questions.Skip(summary.Questions).ToList();
        var from = kept.Count > 0 ? kept[0].Start : _messages.Count;
        _messages.RemoveRange(0, from);
        _messages.Insert(0, new MessageParam { Role = Role.Assistant, Content = new List<ContentBlockParam> { summary.Block } });
        _questions.Clear();
        _questions.AddRange(kept.Select(q => (q.Start - from + 1, q.Length)));
        Summary = summary;
        SummarisedQuestions += summary.Questions;
        ChatTokens = 0;
        return true;
    }

    /// <summary>A long value counts up to here: a picture or a PDF is far longer as text than as tokens.</summary>
    private const int LongestCounted = 20_000;

    private static int LengthOf(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Object => json.EnumerateObject().Sum(p => p.Name.Length + LengthOf(p.Value)),
        JsonValueKind.Array => json.EnumerateArray().Sum(LengthOf),
        JsonValueKind.String => Math.Min(json.GetString()!.Length, LongestCounted),
        _ => 4,
    };

    public ConversationFocus Focus { get; } = new();

    /// <summary>What Proton keeps track of for the user that this chat was already told of: each is brought up once.</summary>
    public HashSet<long> FollowUpsTold { get; } = [];

    /// <summary>The records tools have returned in this conversation: the only ones Proton may offer as choices.</summary>
    public Dictionary<(ProtonRefType Type, long Id), ProtonRef> Known { get; } = [];

    /// <summary>The options of the last reply that offered any; a pick must be one of them.</summary>
    public IReadOnlyList<Ui.ProtonChoice> OfferedChoices { get; set; } = [];

    /// <summary>The quick replies offered with them; a click must be one of these.</summary>
    public IReadOnlyList<Ui.ProtonQuickReply> OfferedReplies { get; set; } = [];

    /// <summary>The last reply's suggested replies: a tap names one by its place, and the text is taken from here.</summary>
    public IReadOnlyList<string> OfferedSuggestions { get; set; } = [];

    // a confirmation can arrive while a question is being answered
    private readonly Lock _pendingLock = new();
    private readonly Dictionary<Guid, DateTime> _pending = [];

    /// <summary>A proposal is waiting for its Confirm (until the user decides or it expires).</summary>
    public bool HasPendingAction(DateTime now)
    {
        lock (_pendingLock)
        {
            return _pending.Values.Any(expires => expires > now);
        }
    }

    public void Proposed(Guid actionId, DateTime expiresAt)
    {
        lock (_pendingLock)
        {
            _pending[actionId] = expiresAt;
        }
    }

    /// <summary>The user confirmed or cancelled a proposal: it waits no more.</summary>
    public void Decided(Guid actionId)
    {
        lock (_pendingLock)
        {
            _pending.Remove(actionId);
        }
    }

    private const int SaidKept = 30;

    private readonly Queue<string> _said = new();

    /// <summary>
    /// The questions the user typed or said aloud (not picked or tapped), newest last: where amounts, addresses and
    /// recipients may come from.
    /// </summary>
    public IReadOnlyCollection<string> Said => _said;

    public void RememberSaid(string text)
    {
        _said.Enqueue(text);
        while (_said.Count > SaidKept)
        {
            _said.Dequeue();
        }
    }

    /// <summary>Questions and answers a chat remembers as they were shown: more than a recap has room for.</summary>
    public const int MaxExchanges = 40;

    private const int VoiceExchanges = 3;
    private const int VoiceTextLength = 400;

    private readonly Queue<ProtonPastExchange> _exchanges = new();

    private bool _startedAfresh;

    /// <summary>
    /// What was asked and answered before the chat lost its messages (<see cref="ProtonRecap"/>), oldest first. Empty
    /// while the messages are there, and again once a question after it is answered: the recap is in the messages then.
    /// </summary>
    public IReadOnlyList<ProtonPastExchange> Past => _startedAfresh ? [.. _exchanges] : [];

    /// <summary>Datasets a conversation keeps: enough for the last few answers' charts and tables to be shown again.</summary>
    public const int MaxDatasets = 12;

    private readonly List<Ui.ProtonHeldDataset> _datasets = [];

    /// <summary>
    /// The datasets tools returned in this chat, newest last: present_data can show any of them in another form, from
    /// the same values. Kept when the chat is summarised or starts afresh (they are values, not messages); a carried-on
    /// chat starts without.
    /// </summary>
    public IReadOnlyList<Ui.ProtonHeldDataset> Datasets => _datasets;

    /// <summary>The number the next dataset's id takes, so ids are never reused in a chat.</summary>
    public int NextDataset { get; private set; } = 1;

    public void Keep(IEnumerable<Ui.ProtonHeldDataset> datasets, int next)
    {
        _datasets.AddRange(datasets);
        if (_datasets.Count > MaxDatasets)
        {
            _datasets.RemoveRange(0, _datasets.Count - MaxDatasets);
        }

        NextDataset = Math.Max(NextDataset, next);
    }

    /// <summary>Places a conversation keeps: what the last few answers' lookups show on.</summary>
    public const int MaxPlaces = 40;

    private readonly List<Ui.ProtonHeldPlace> _places = [];

    /// <summary>Where this chat's lookups show in the app, newest last, so an answer can rest on one from an earlier question. Kept as the datasets are.</summary>
    public IReadOnlyList<Ui.ProtonHeldPlace> Places => _places;

    /// <summary>The number the next place's id takes, so ids are never reused in a chat.</summary>
    public int NextPlace { get; private set; } = 1;

    public void KeepPlaces(IEnumerable<Ui.ProtonHeldPlace> places, int next)
    {
        _places.AddRange(places);
        if (_places.Count > MaxPlaces)
        {
            _places.RemoveRange(0, _places.Count - MaxPlaces);
        }

        NextPlace = Math.Max(NextPlace, next);
    }

    /// <summary>The last few questions and answers, shortened: what a new voice session starts from.</summary>
    public IReadOnlyList<(string Question, string Answer)> Exchanges
        => [.. _exchanges.TakeLast(VoiceExchanges).Select(e => (ProtonText.Cut(e.Question, VoiceTextLength)!, ProtonText.Cut(e.Answer, VoiceTextLength)!))];

    /// <summary>Keeps a question and its answer as they were shown: what a recap is made of.</summary>
    public void RememberExchange(ProtonPastExchange exchange)
    {
        _startedAfresh = false;
        _exchanges.Enqueue(exchange);
        while (_exchanges.Count > MaxExchanges)
        {
            _exchanges.Dequeue();
        }
    }

    /// <summary>
    /// Starts the chat afresh under the same id when it is too long to carry on and couldn't be summarised: the messages
    /// go, and the next question gets a recap instead. What the tools found (focus, known records, offered options)
    /// stays, and so do pending proposals and their notes, which belong to this id.
    /// </summary>
    public void StartAfresh()
    {
        _messages.Clear();
        _questions.Clear();
        (Upkeep, Summary, SummarisedQuestions, ChatTokens) = (null, null, 0, 0);
        _startedAfresh = true;
    }

    /// <summary>
    /// Carries on a saved chat the server no longer held, from its questions and answers and what was shown with them.
    /// Anything else the tools found then is gone, so the model looks it up again.
    /// </summary>
    public void Resume(IEnumerable<ProtonPastExchange> exchanges, IEnumerable<string> said)
    {
        foreach (var exchange in exchanges)
        {
            RememberExchange(exchange);
        }

        foreach (var words in said)
        {
            RememberSaid(words);
        }

        StartAfresh();
    }

    private readonly Queue<string> _actionNotes = new();

    /// <summary>
    /// What became of the actions the user confirmed or cancelled since the last question, as the confirmation flow
    /// recorded it (never the model): told to the model with the next question, then dropped.
    /// </summary>
    public void NoteAction(string note)
    {
        lock (_actionNotes)
        {
            _actionNotes.Enqueue(note);
            while (_actionNotes.Count > 5)
            {
                _actionNotes.Dequeue();
            }
        }
    }

    public IReadOnlyList<string> TakeActionNotes()
    {
        lock (_actionNotes)
        {
            var notes = _actionNotes.ToList();
            _actionNotes.Clear();
            return notes;
        }
    }

    /// <summary>One question at a time per conversation.</summary>
    public bool TryBegin() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

    public void End() => Interlocked.Exchange(ref _busy, 0);
}

/// <summary>
/// What the conversation is currently about, updated from the tools' results (not guessed from the text): the latest
/// project, client and people, and the latest period. Shown to the model with each question so "it", "they" and
/// "the month before" resolve the same way every time.
/// </summary>
public sealed class ConversationFocus
{
    public ProtonRef? Project { get; private set; }

    public ProtonRef? Client { get; private set; }

    public IReadOnlyList<ProtonRef> People { get; private set; } = [];

    public DayRange? Period { get; private set; }

    /// <summary>What the last analysis compared <see cref="Period"/> with.</summary>
    public DayRange? ComparedWith { get; private set; }

    /// <summary>What the last analysis looked at ("Hours compared", "Design money compared").</summary>
    public string? Analysis { get; private set; }

    public string? Topic { get; private set; }

    /// <summary>Takes in a successful tool call. A call about exactly one record of a kind makes that record the focus.</summary>
    public void Take(ProtonToolResult result)
    {
        if (result.Status != ProtonToolStatus.Ok)
        {
            return;
        }

        Topic = result.Tool;
        Period = result.Period ?? Period;
        if (result.Basis is { } basis)
        {
            ComparedWith = basis.ComparedWith;
            Analysis = basis.Label;
        }

        var projects = result.Refs.Where(r => r.Type == ProtonRefType.Project).Distinct().ToList();
        if (projects.Count == 1)
        {
            Project = projects[0];
        }

        var clients = result.Refs.Where(r => r.Type == ProtonRefType.Client).Distinct().ToList();
        if (clients.Count == 1)
        {
            Client = clients[0];
        }

        var people = result.Refs.Where(r => r.Type == ProtonRefType.Person).DistinctBy(r => r.Id).ToList();
        if (people.Count > 0)
        {
            People = people.Take(10).ToList();
        }
    }

    public string Describe()
    {
        var parts = new List<string>();
        if (Project is { } project)
        {
            parts.Add($"project #{project.Id} \"{project.Name}\"");
        }

        if (Client is { } client)
        {
            parts.Add($"client #{client.Id} \"{client.Name}\"");
        }

        if (People.Count > 0)
        {
            parts.Add("people " + string.Join(", ", People.Select(p => $"#{p.Id} {p.Name}")));
        }

        if (Period is { } period)
        {
            parts.Add($"period {period.From:yyyy-MM-dd} to {period.To:yyyy-MM-dd}");
        }

        if (ComparedWith is { } compared)
        {
            parts.Add($"compared with {compared.From:yyyy-MM-dd} to {compared.To:yyyy-MM-dd}");
        }

        if (Analysis is { } analysis)
        {
            parts.Add($"last analysis: {analysis}");
        }

        if (Topic is { } topic)
        {
            parts.Add($"last looked up with {topic}");
        }

        return parts.Count == 0 ? "nothing yet" : string.Join("; ", parts);
    }
}
