using System.ComponentModel.DataAnnotations;

namespace ID_Indetails.api.Configuration.Options;

/// <summary>
/// Proton, the read-only company assistant. Off unless <see cref="Enabled"/> is set and an API key is configured.
/// The key comes from user secrets locally and the <c>Proton__ApiKey</c> environment variable in production.
/// </summary>
public sealed class ProtonOptions
{
    public const string SectionName = "Proton";

    public bool Enabled { get; init; }

    public string ApiKey { get; init; } = string.Empty;

    [Required]
    public string Model { get; init; } = "claude-haiku-5-5";

    /// <summary>low, medium, high, xhigh or max. Medium: money answers need the model to keep agreed and received figures apart.</summary>
    [RegularExpression("^(low|medium|high|xhigh|max)$")]
    public string Effort { get; init; } = "medium";

    [Range(1_000, 64_000)]
    public int MaxOutputTokens { get; init; } = 8_000;

    /// <summary>
    /// Model calls an ordinary question gets: each round of tools is one, and the last is for the answer. A question
    /// that needs more grows into an investigation (<see cref="Investigation"/>).
    /// </summary>
    [Range(1, 20)]
    public int MaxRoundTrips { get; init; } = 8;

    /// <summary>Lookups an ordinary question gets, before it grows into an investigation.</summary>
    [Range(1, 40)]
    public int MaxToolCallsPerQuestion { get; init; } = 12;

    /// <summary>
    /// Sums (calculate, add_up) one question may have worked out, investigation or not. They read no data, so they use
    /// none of its lookups; this only ends a loop. The model calls, time and cost they take count as ever.
    /// </summary>
    [Range(1, 200)]
    public int MaxCalculationsPerQuestion { get; init; } = 30;

    /// <summary>What a question may grow to when the model needs more than the ordinary limits and is still finding things.</summary>
    public ProtonInvestigationOptions Investigation { get; init; } = new();

    /// <summary>Of a question's time, what is kept for writing the answer once something has been found; never over a third of it.</summary>
    [Range(5, 120)]
    public int AnswerReserveSeconds { get; init; } = 30;

    /// <summary>A streamed model call that writes nothing for this long is given up and the answer asked for again, once something has been found.</summary>
    [Range(10, 300)]
    public int ModelSilenceSeconds { get; init; } = 60;

    [Range(5, 300)]
    public int ModelTimeoutSeconds { get; init; } = 40;

    [Range(1, 120)]
    public int ToolTimeoutSeconds { get; init; } = 20;

    /// <summary>The whole question, every model call and tool included. Stays under nginx's 60-second read timeout on /api.</summary>
    [Range(10, 600)]
    public int QuestionTimeoutSeconds { get; init; } = 55;

    /// <summary>
    /// The whole question on the streaming endpoint. It may run longer: its pings keep the connection busy, so no
    /// proxy's read timeout is reached while Proton works.
    /// </summary>
    [Range(10, 600)]
    public int StreamQuestionTimeoutSeconds { get; init; } = 120;

    /// <summary>How long a proposed action can be confirmed: enough to read the card, short enough that it doesn't apply to a project that has moved on.</summary>
    [Range(1, 60)]
    public int ActionMinutes { get; init; } = 10;

    [Range(5, 240)]
    public int ConversationIdleMinutes { get; init; } = 30;

    /// <summary>The company's monthly budget in USD before top-ups. Only super admins see money figures.</summary>
    [Range(0, 1_000_000)]
    public decimal MonthlyBudgetUsd { get; init; } = 50m;

    /// <summary>
    /// What each text question holds of the budget while it is answered, in USD: an estimate above a typical question's
    /// cost, so questions asked at once can't together spend past the budget. Let go once the real cost is recorded.
    /// </summary>
    [Range(0, 100)]
    public decimal QuestionHoldUsd { get; init; } = 0.25m;

    /// <summary>Questions each person may ask a month: the allowance people see instead of costs.</summary>
    [Range(1, 100_000)]
    public int MonthlyQuestionsPerUser { get; init; } = 300;

    /// <summary>
    /// Past this many tools for a person, all but the core set are deferred: named in the prompt and loaded with
    /// <c>search_tools</c>, so the model keeps choosing well as the list grows.
    /// </summary>
    [Range(10, 500)]
    public int DeferToolsAbove { get; init; } = 55;

    /// <summary>Analytical tools that load every project's money or all of a period's work: at most this many per ordinary question.</summary>
    [Range(1, 20)]
    public int MaxHeavyToolCallsPerQuestion { get; init; } = 4;

    /// <summary>How long a chat may grow before its older questions are summarised.</summary>
    public ProtonContextOptions Context { get; init; } = new();

    public ProtonPrices Prices { get; init; } = new();

    /// <summary>The stronger model a question goes on with once it turns out to be analysis.</summary>
    public ProtonAnalysisOptions Analysis { get; init; } = new();

    public ProtonInsightOptions Insights { get; init; } = new();

    public ProtonActionOptions Actions { get; init; } = new();

    /// <summary>Looking things up online with the model provider's own web search and fetch. Off unless switched on.</summary>
    public ProtonWebOptions Web { get; init; } = new();

    /// <summary>The company's cash forecast: its pace, its cases, and the country whose outlook Proton looks up.</summary>
    public ProtonForecastOptions Forecast { get; init; } = new();

    public ProtonVoiceOptions Voice { get; init; } = new();

    public ProtonHistoryOptions History { get; init; } = new();

    public ProtonVisualOptions Visuals { get; init; } = new();

    public ProtonFileOptions Files { get; init; } = new();

    public ProtonSuggestionOptions Suggestions { get; init; } = new();

    public ProtonSocialPlanningOptions SocialPlanning { get; init; } = new();

    public ProtonMemoryFileOptions MemoryFile { get; init; } = new();

    public ProtonOfferOptions Offers { get; init; } = new();

    public ProtonFollowUpOptions FollowUps { get; init; } = new();

    /// <summary>
    /// The businesses the app doesn't show here (domain codes; none by default). Proton says they aren't available here
    /// and opens nothing of theirs. The demo hides Execution, as its client does (docs/demo.md).
    /// </summary>
    public string[] HiddenDomains { get; init; } = [];

    /// <summary>
    /// The permissions whose part of the app its client doesn't show (<c>boa:manage</c> on the demo): Proton has no
    /// tool, tab or window that needs one, and never lists it among the permissions.
    /// </summary>
    public string[] HiddenPermissions { get; init; } = [];
}

/// <summary>
/// The limits of a question that turned out to need more (docs/proton.md, "How far a question goes"). None is ever
/// less than the ordinary one. An investigation also stops looking once it has cost <see cref="ProtonOptions.QuestionHoldUsd"/>,
/// what it holds of the month's budget.
/// </summary>
public sealed class ProtonInvestigationOptions
{
    /// <summary>Off, every question keeps the ordinary limits.</summary>
    public bool Enabled { get; init; } = true;

    [Range(1, 60)]
    public int MaxToolCalls { get; init; } = 24;

    [Range(1, 30)]
    public int MaxRoundTrips { get; init; } = 12;

    [Range(1, 20)]
    public int MaxHeavyToolCalls { get; init; } = 8;

    [Range(1, 10)]
    public int MaxFileReads { get; init; } = 4;

    /// <summary>The whole question, on the streaming endpoint only: a plain reply still has to come before nginx's 60 seconds.</summary>
    [Range(10, 600)]
    public int TimeoutSeconds { get; init; } = 240;
}

/// <summary>
/// The analysis model (docs/proton.md, "Which model answers"). <see cref="ProtonOptions.Model"/> starts every question;
/// one that compares, forecasts, tries a what-if or puts several lookups together goes on with this one. Only a question
/// asked in the chat and streamed can: a spoken one can't wait for it, and a background run keeps the everyday model.
/// The defaults and what they rest on are in docs/proton-models.md.
/// </summary>
public sealed class ProtonAnalysisOptions
{
    /// <summary>Off, <see cref="ProtonOptions.Model"/> answers everything.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>May be the everyday model itself with a higher <see cref="Effort"/>. Change <see cref="Prices"/> with it.</summary>
    public string Model { get; init; } = "claude-sonnet-5-6";

    /// <summary>low, medium, high, xhigh or max.</summary>
    public string Effort { get; init; } = "medium";

    /// <summary>A question that has found this many different things by looking up is analysis, whatever tools it used.</summary>
    public int AfterLookups { get; init; } = 4;

    /// <summary>
    /// A question this soon after an analysis in the same chat starts with the analysis model. The default is how long
    /// the provider keeps the prompt cached; 0 starts every question with the everyday model.
    /// </summary>
    public int FollowUpMinutes { get; init; } = 5;

    /// <summary>What the question holds of the budget from then on, in USD, instead of <see cref="ProtonOptions.QuestionHoldUsd"/>.</summary>
    public decimal QuestionHoldUsd { get; init; } = 1m;

    /// <summary>Once this share of the month's budget is used, the everyday model answers everything until the next month or a top-up.</summary>
    public int MaxBudgetUsedPct { get; init; } = 80;

    /// <summary>The everyday model reads an analytical answer once more against its lookups before it is final (docs/proton.md, "The second look").</summary>
    public bool SecondLook { get; init; } = true;

    /// <summary>USD per million tokens of <see cref="Model"/>. The defaults are Claude Sonnet 5.6's list prices, one rate card for any length.</summary>
    public ProtonPrices Prices { get; init; } = new()
    {
        InputPerMillion = 2m,
        OutputPerMillion = 10m,
        CacheReadPerMillion = 0.10m,
        CacheWritePerMillion = 2.50m,
        LongPromptAboveTokens = 0,
    };
}

/// <summary>
/// What a chat keeps word for word (docs/proton.md, "What a chat remembers"). Every question sends the chat again with
/// everything its tools returned, so a long one is summarised by the model, all but its latest questions.
/// </summary>
public sealed class ProtonContextOptions
{
    /// <summary>
    /// The chat's own tokens, past which its older questions are summarised. Proton's instructions and tools aren't part
    /// of it: they come with every question whatever the chat.
    /// </summary>
    [Range(5_000, 500_000)]
    public int MaxChatTokens { get; init; } = 25_000;

    /// <summary>Off, a chat past the limit starts afresh from a recap of its questions and answers instead.</summary>
    public bool Summaries { get; init; } = true;
}

/// <summary>
/// "Plan with Proton" runs on the Social media area's Calendar (docs/social-media.md, "Planning with Proton"): a
/// campaign is one question with room for more reading than a chat question, run in the background. The chat's own
/// limits don't change.
/// </summary>
public sealed class ProtonSocialPlanningOptions
{
    /// <summary>The background worker that plans the runs. Off, runs wait queued.</summary>
    public bool WorkerEnabled { get; init; } = true;

    /// <summary>Tool calls for one campaign, against the chat's <see cref="ProtonOptions.MaxToolCallsPerQuestion"/>.</summary>
    [Range(1, 40)]
    public int MaxToolCalls { get; init; } = 24;

    /// <summary>Model calls for one campaign, against the chat's <see cref="ProtonOptions.MaxRoundTrips"/>.</summary>
    [Range(1, 20)]
    public int MaxRoundTrips { get; init; } = 12;

    /// <summary>Project files read for one campaign, against the chat's <see cref="ProtonFileOptions.MaxReadsPerQuestion"/>.</summary>
    [Range(1, 10)]
    public int MaxFileReads { get; init; } = 4;

    /// <summary>The whole of one campaign, every model call and tool included.</summary>
    [Range(30, 600)]
    public int TimeoutSeconds { get; init; } = 180;

    /// <summary>What one campaign is expected to cost while too few have been planned to tell.</summary>
    [Range(0, 100)]
    public decimal FallbackUsdPerCampaign { get; init; } = 0.12m;

    /// <summary>The latest planned campaigns the estimate takes the median of.</summary>
    [Range(1, 500)]
    public int EstimateFromLast { get; init; } = 20;

    /// <summary>Fewer planned campaigns than this, and the estimate uses <see cref="FallbackUsdPerCampaign"/>.</summary>
    [Range(1, 100)]
    public int FallbackRunsNeeded { get; init; } = 3;

    /// <summary>
    /// How long a run given money for media waits for what Higgsfield is making for a campaign before planning its posts
    /// with what is ready. A clip takes a few minutes.
    /// </summary>
    [Range(0, 1800)]
    public int MediaWaitSeconds { get; init; } = 600;

    /// <summary>How often that wait looks whether the media is ready.</summary>
    [Range(1, 60)]
    public int MediaCheckSeconds { get; init; } = 10;
}

/// <summary>Replies Proton suggests in the discussions with clients: how many a person gets a day, and how much each reads and writes.</summary>
public sealed class ProtonSuggestionOptions
{
    [Range(1, 500)]
    public int MaxPerDay { get; init; } = 40;

    /// <summary>The latest chat messages the suggestion is written from.</summary>
    [Range(1, 50)]
    public int MessagesRead { get; init; } = 20;

    [Range(50, 2_000)]
    public int MaxOutputTokens { get; init; } = 400;

    /// <summary>The budget held while a suggestion is written: one short call costs far less.</summary>
    [Range(0.001, 1)]
    public decimal HoldUsd { get; init; } = 0.02m;
}

/// <summary>
/// What read_project_file may read of a project file, so one file can't take a question's whole budget: its size, a
/// PDF's pages and a video's pictures at a time, and how much text. Videos need ffmpeg and ffprobe on the server.
/// </summary>
public sealed class ProtonFileOptions
{
    [Range(1_000_000, 30_000_000)]
    public long MaxBytes { get; init; } = 25_000_000;

    /// <summary>A PDF's pages read at once; the model can ask for the next ones.</summary>
    [Range(1, 50)]
    public int MaxPdfPages { get; init; } = 20;

    /// <summary>Pictures taken evenly through a video. The sound isn't read.</summary>
    [Range(1, 40)]
    public int MaxVideoFrames { get; init; } = 16;

    [Range(1_000, 200_000)]
    public int MaxTextCharacters { get; init; } = 60_000;

    /// <summary>File reads per question: each can be tens of thousands of tokens.</summary>
    [Range(1, 5)]
    public int MaxReadsPerQuestion { get; init; } = 2;

    /// <summary>Empty turns video reading off.</summary>
    public string FfmpegPath { get; init; } = "ffmpeg";

    public string FfprobePath { get; init; } = "ffprobe";

    [Range(5, 120)]
    public int VideoTimeoutSeconds { get; init; } = 30;
}

/// <summary>
/// Charts, tables and headline figures in answers (present_data). Off, the tool stays listed (so the prompt cache
/// holds) but refuses, and answers are words only.
/// </summary>
public sealed class ProtonVisualOptions
{
    public bool Enabled { get; init; } = true;

    [Range(1, 10)]
    public int MaxBlocksPerAnswer { get; init; } = 3;

    /// <summary>How old data may be and still be shown: older, it is read again first.</summary>
    [Range(1, 240)]
    public int DatasetMinutes { get; init; } = 15;
}

/// <summary>Saved chats: how long one nobody uses is kept before the daily job deletes it.</summary>
public sealed class ProtonHistoryOptions
{
    [Range(1, 3650)]
    public int RetentionDays { get; init; } = 90;

    /// <summary>Off in tests, so the job doesn't run behind them.</summary>
    public bool CleanupEnabled { get; init; } = true;
}

/// <summary>
/// Proton's web search and web fetch, run by the model provider (Anthropic) on its side. Off by default
/// (<c>Proton__Web__Enabled</c>): searches cost $10 per 1,000 on top of the tokens their results add. A fetch only
/// reads an address already in the conversation.
/// </summary>
public sealed class ProtonWebOptions
{
    public bool Enabled { get; init; }

    [Range(1, 20)]
    public int MaxSearchesPerQuestion { get; init; } = 5;

    /// <summary>0 leaves web fetch out and keeps web search.</summary>
    [Range(0, 20)]
    public int MaxFetchesPerQuestion { get; init; } = 3;
}

/// <summary>
/// Talking to Proton through OpenAI's GPT-Live: the live model listens and speaks, and hands every question to the
/// same Proton agent as the text chat. Off unless <see cref="Enabled"/> is set and a key is configured; the key comes
/// from user secrets locally and the <c>Proton__Voice__ApiKey</c> environment variable in production.
/// </summary>
public sealed class ProtonVoiceOptions
{
    public bool Enabled { get; init; }

    public string ApiKey { get; init; } = string.Empty;

    [Required]
    public string Model { get; init; } = "gpt-live-1";

    /// <summary>One of the live model's voices; it can't change during a session.</summary>
    [Required]
    public string Voice { get; init; } = "marin";

    /// <summary>The provider's API, sessions are created under it and the server's watch attaches to it.</summary>
    [Required]
    public string BaseUrl { get; init; } = "https://api.openai.com/v1/";

    /// <summary>The provider's price per minute of voice, billed per second, to estimate cost.</summary>
    [Range(0, 100)]
    public decimal PricePerMinuteUsd { get; init; } = 0.05m;

    /// <summary>A session is closed by the server after this long, whatever the browser does.</summary>
    [Range(1, 60)]
    public int MaxSessionMinutes { get; init; } = 10;

    /// <summary>How long a closing session may take to report its final usage before the server gives up on it.</summary>
    [Range(1, 120)]
    public int CloseWaitSeconds { get; init; } = 15;

    public bool IsOn => Enabled && !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>
    /// The model that writes voice notes out in words (<c>POST {BaseUrl}audio/transcriptions</c>), with the same key: the
    /// ones people send Proton, and daily logs' while the company allows it (<c>company_settings.voice_transcripts</c>).
    /// </summary>
    [Required]
    public string TranscriptionModel { get; init; } = "gpt-transcribe";

    /// <summary>The provider's price per minute written out, to estimate cost.</summary>
    [Range(0, 100)]
    public decimal TranscriptionPricePerMinuteUsd { get; init; } = 0.0045m;

    /// <summary>What a voice note sent to Proton holds of the month's budget while it is written out: more than the longest costs.</summary>
    [Range(0, 10)]
    public decimal NoteHoldUsd { get; init; } = 0.05m;

    /// <summary>Off in tests, which run the transcripts themselves.</summary>
    public bool TranscriptWorkerEnabled { get; init; } = true;

    /// <summary>Voice notes older than this are left as they are: switching transcripts on doesn't send old recordings.</summary>
    [Range(1, 90)]
    public int TranscriptMaxAgeDays { get; init; } = 7;

    /// <summary>A voice note is written out only with a key to send it with.</summary>
    public bool CanTranscribe => !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>
/// Which kinds of change Proton may propose, and how many (docs/proton.md, "The action engine"). Everything outside Core is off
/// until it is switched on here; a switched-off kind keeps its tools (so the prompt cache holds) but refuses them.
/// </summary>
public sealed class ProtonActionOptions
{
    /// <summary>All of Proton's actions, Core included: off means it proposes nothing.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Completing, archiving and reopening projects.</summary>
    public bool Lifecycle { get; init; }

    public bool Deletes { get; init; }

    /// <summary>People's details, deactivating and reactivating, sessions and sign-in.</summary>
    public bool Access { get; init; }

    public bool CompanyRules { get; init; }

    /// <summary>Working time, hour excuses and schedules.</summary>
    public bool PayRules { get; init; }

    public bool Money { get; init; }

    /// <summary>Sending messages as the person.</summary>
    public bool Messaging { get; init; }

    /// <summary>Changing the company's public website: its projects, services, offices, and taking it down.</summary>
    public bool Website { get; init; }

    /// <summary>Social media drafts: writing a post, planning a campaign, sending a draft for approval. Never publishing.</summary>
    public bool Social { get; init; }

    /// <summary>Proposals waiting for a Confirm at once, per conversation.</summary>
    [Range(1, 10)]
    public int MaxPendingActions { get; init; } = 3;

    [Range(1, 1_000)]
    public int MaxConfirmedActionsPerHour { get; init; } = 30;

    [Range(1, 500)]
    public int MaxMessagesPerDay { get; init; } = 20;

    /// <summary>
    /// Emails sent outside the company per person per company day (invoices, BOQs, quotes, invitations, messages to the developer):
    /// Proton calls the services, not the rate-limited endpoints, so this stands in for their limit.
    /// </summary>
    [Range(1, 500)]
    public int MaxExternalSendsPerDay { get; init; } = 20;

    public bool IsOn(Proton.Actions.ProtonFamily family) => Enabled && family switch
    {
        Proton.Actions.ProtonFamily.Core => true,
        Proton.Actions.ProtonFamily.Lifecycle => Lifecycle,
        Proton.Actions.ProtonFamily.Deletes => Deletes,
        Proton.Actions.ProtonFamily.Access => Access,
        Proton.Actions.ProtonFamily.CompanyRules => CompanyRules,
        Proton.Actions.ProtonFamily.PayRules => PayRules,
        Proton.Actions.ProtonFamily.Money => Money,
        Proton.Actions.ProtonFamily.Messaging => Messaging,
        Proton.Actions.ProtonFamily.Website => Website,
        Proton.Actions.ProtonFamily.Social => Social,
        _ => false,
    };
}

/// <summary>
/// When a measured change may be called notable or unusual (docs/proton.md, "Analysis"), and the owner's thresholds for
/// Financial Intelligence's risks and expense anomalies (docs/finance.md, "Financial Intelligence"). Without one of
/// these rules firing, nothing is called notable, unusual or at risk.
/// </summary>
/// <summary>
/// The company's cash forecast (<c>Proton:Forecast</c>): the months its pace is taken over and how far each case
/// falls short of it. The cases are the owner's: Proton only says which one the country's outlook supports.
/// </summary>
public sealed class ProtonForecastOptions
{
    /// <summary>The country the company works in, whose economy, news and security Proton looks up online.</summary>
    [Required, StringLength(80)]
    public string Country { get; init; } = "Lebanon";

    /// <summary>The full months before this one that money in is averaged over.</summary>
    [Range(1, 24)]
    public int ReceiptsMonths { get; init; } = 6;

    /// <summary>The full months before this one that costs are averaged over.</summary>
    [Range(1, 24)]
    public int CostMonths { get; init; } = 3;

    /// <summary>Money in, in the cautious case, as a share of the recent pace.</summary>
    [Range(0, 1)]
    public decimal CautiousIncome { get; init; } = 0.7m;

    /// <summary>Money in, in the worse case, as a share of the recent pace.</summary>
    [Range(0, 1)]
    public decimal WorseIncome { get; init; } = 0.4m;

    /// <summary>In the cautious case, invoices overdue longer than this many days are taken as at risk; in the worse case, all of them.</summary>
    [Range(1, 3650)]
    public int CautiousOverdueDays { get; init; } = 90;
}

public sealed class ProtonInsightOptions
{
    [Range(1, 1_000)]
    public int NotablePct { get; init; } = 30;

    [Range(0, 10_000)]
    public decimal NotableHours { get; init; } = 10m;

    [Range(0, 10_000_000)]
    public decimal NotableUsd { get; init; } = 1_000m;

    [Range(1, 100)]
    public decimal UnusualHigh { get; init; } = 1.5m;

    [Range(0, 1)]
    public decimal UnusualLow { get; init; } = 0.5m;

    [Range(2, 12)]
    public int BaselinePeriods { get; init; } = 4;

    [Range(1, 365)]
    public int TargetSoonDays { get; init; } = 14;

    /// <summary>A site's money is short when the site money timeline sees it run out within this many working days.</summary>
    [Range(1, 312)]
    public int RunwayWorkingDays { get; init; } = 24;

    /// <summary>How many months back the risks list settlements on finished projects (Q10).</summary>
    [Range(1, 120)]
    public int SettlementMonths { get; init; } = 12;

    /// <summary>The months before a category's month that its average is taken over (Q16).</summary>
    [Range(2, 24)]
    public int ExpenseBaselineMonths { get; init; } = 6;

    /// <summary>A category's month is unusual at this many times its average, when it also reaches <see cref="ExpenseHighUsd"/> (Q16).</summary>
    [Range(1, 100)]
    public decimal ExpenseHighRatio { get; init; } = 1.5m;

    [Range(0, 10_000_000)]
    public decimal ExpenseHighUsd { get; init; } = 1_000m;

    /// <summary>An item's unit cost is unusual this many percent above the average of its last <see cref="UnitCostPurchases"/> purchases (Q16).</summary>
    [Range(1, 1_000)]
    public int UnitCostJumpPct { get; init; } = 25;

    [Range(1, 20)]
    public int UnitCostPurchases { get; init; } = 3;

    /// <summary>
    /// Two expenses on one project with the same item, amount and currency, this many days apart or less, may be one typed
    /// twice; 0 is the same day.
    /// </summary>
    [Range(0, 31)]
    public int DuplicateDays { get; init; } = 0;

    /// <summary>Workload (15 Dec 2026): overtime in the last 4 weeks that makes a Design employee overloaded on its own.</summary>
    [Range(1, 200)]
    public int LoadOvertimeHours { get; init; } = 12;

    /// <summary>Workload: requirements assigned to someone and due in the next 2 weeks that make a sign.</summary>
    [Range(1, 100)]
    public int LoadDueRequirements { get; init; } = 3;

    /// <summary>Workload: someone's projects or sites due in the next 2 weeks (or overdue) that make a sign.</summary>
    [Range(1, 50)]
    public int LoadDueProjects { get; init; } = 2;

    /// <summary>Workload: open projects a Design employee worked on in the last 2 weeks that make a sign.</summary>
    [Range(2, 50)]
    public int LoadSpreadProjects { get; init; } = 4;

    /// <summary>Workload: active sites that make a site staff member overloaded on their own.</summary>
    [Range(2, 50)]
    public int LoadManySites { get; init; } = 4;

    /// <summary>Workload: active sites that make a sign.</summary>
    [Range(2, 50)]
    public int LoadSites { get; init; } = 3;

    /// <summary>Workload: logged under this percentage of the hours there were to log in the last 4 weeks shows room.</summary>
    [Range(1, 100)]
    public int LoadRoomPacePct { get; init; } = 80;

    /// <summary>Workload: off this many working days or more in the next 2 weeks keeps someone from having room.</summary>
    [Range(1, 14)]
    public int LoadAwayWorkingDays { get; init; } = 3;

    /// <summary>Pipeline (16 Dec 2026): an invoice due, or a lead's deadline, within this many days is "due soon".</summary>
    [Range(1, 120)]
    public int PipelineDueSoonDays { get; init; } = 30;

    /// <summary>Pipeline: a price sent this many days ago or more and still not agreed is worth chasing.</summary>
    [Range(1, 365)]
    public int PipelineChaseQuoteDays { get; init; } = 21;

    /// <summary>Pipeline: how many quotes, projects and leads each list names.</summary>
    [Range(1, 50)]
    public int PipelineTopItems { get; init; } = 10;
}

/// <summary>
/// USD per million tokens of <see cref="ProtonOptions.Model"/>, used to estimate cost. The defaults are Claude Haiku
/// 5.5's list prices: cache reads at 0.1x the input price, five-minute cache writes at 1.25x, and a second rate card
/// for a model call whose prompt is longer than 100,000 tokens. Change them with the model.
/// </summary>
public sealed class ProtonPrices
{
    [Range(0, 1_000)]
    public decimal InputPerMillion { get; init; } = 0.10m;

    [Range(0, 1_000)]
    public decimal OutputPerMillion { get; init; } = 0.50m;

    [Range(0, 1_000)]
    public decimal CacheReadPerMillion { get; init; } = 0.01m;

    [Range(0, 1_000)]
    public decimal CacheWritePerMillion { get; init; } = 0.125m;

    /// <summary>Each web search the provider runs when Proton:Web is on: $10 per 1,000.</summary>
    [Range(0, 1)]
    public decimal WebSearchUsd { get; init; } = 0.01m;

    /// <summary>A call whose prompt (cached or not) is longer than this many tokens is priced at the Long… rates; 0 for one rate card.</summary>
    [Range(0, 10_000_000)]
    public int LongPromptAboveTokens { get; init; } = 100_000;

    [Range(0, 1_000)]
    public decimal LongInputPerMillion { get; init; } = 0.50m;

    [Range(0, 1_000)]
    public decimal LongOutputPerMillion { get; init; } = 2.50m;

    [Range(0, 1_000)]
    public decimal LongCacheReadPerMillion { get; init; } = 0.05m;

    [Range(0, 1_000)]
    public decimal LongCacheWritePerMillion { get; init; } = 0.625m;
}

/// <summary>
/// Proton asking before it speaks (docs/proton.md, "Asking before it speaks"): how often it may ask a person whether
/// they want to hear something, and how long what it offered counts as told.
/// </summary>
public sealed class ProtonOfferOptions
{
    /// <summary>Off: Proton only ever answers, for everyone. Each person also has their own switch.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The most offers a person gets in one company day.</summary>
    [Range(1, 20)]
    public int MaxPerDay { get; init; } = 3;

    /// <summary>The least time between two offers to the same person.</summary>
    [Range(1, 1_440)]
    public int MinGapMinutes { get; init; } = 30;

    /// <summary>How long something offered counts as told: after that, if it still stands, it may be offered again.</summary>
    [Range(1, 90)]
    public int RememberDays { get; init; } = 7;

    /// <summary>How long an unanswered offer stays the one showing before it counts as ignored.</summary>
    [Range(1, 120)]
    public int OpenMinutes { get; init; } = 10;

    /// <summary>Offers older than this are deleted, with the saved chats' daily clean-up.</summary>
    [Range(7, 3_650)]
    public int RetentionDays { get; init; } = 90;
}

/// <summary>
/// What Proton keeps track of and does later (docs/proton.md, "Following up"): a person's commitments and reminders,
/// and the changes they confirmed for a later time.
/// </summary>
public sealed class ProtonFollowUpOptions
{
    /// <summary>Off: nothing new is tracked or scheduled, nobody is reminded, and scheduled changes wait.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Off: this server leaves the minute's check to another one (and the tests run it by hand).</summary>
    public bool JobEnabled { get; init; } = true;

    /// <summary>The most open commitments one person has at a time.</summary>
    [Range(1, 1_000)]
    public int MaxOpenCommitments { get; init; } = 100;

    /// <summary>How far ahead a commitment can be due.</summary>
    [Range(1, 3_650)]
    public int MaxCommitmentDaysAhead { get; init; } = 730;

    /// <summary>While a promise or something waited for stays open past its time, how often its owner is told again.</summary>
    [Range(1, 720)]
    public int RaiseAgainHours { get; init; } = 24;

    /// <summary>For how many days past its time they are told again; after that it is only listed.</summary>
    [Range(0, 90)]
    public int RaiseForDays { get; init; } = 7;

    /// <summary>A change scheduled nearer than this is simply done on its confirmation.</summary>
    [Range(1, 60)]
    public int MinMinutesAhead { get; init; } = 2;

    /// <summary>How far ahead a change can be scheduled.</summary>
    [Range(1, 365)]
    public int MaxDaysAhead { get; init; } = 90;

    /// <summary>The most scheduled changes one person has waiting.</summary>
    [Range(1, 200)]
    public int MaxScheduled { get; init; } = 20;

    /// <summary>A scheduled change found this long past its time is not run.</summary>
    [Range(1, 168)]
    public int MaxLateHours { get; init; } = 12;

    /// <summary>How many due reminders and scheduled changes one minute's check takes.</summary>
    [Range(1, 500)]
    public int BatchSize { get; init; } = 50;

    /// <summary>Closed commitments older than this are deleted, with the saved chats' daily clean-up.</summary>
    [Range(7, 3_650)]
    public int RetentionDays { get; init; } = 180;

    public Business.Proton.ProtonCommitmentLimits CommitmentLimits => new(MaxOpenCommitments, MaxCommitmentDaysAhead, RaiseAgainHours, RaiseForDays);

    public Business.Proton.ProtonScheduleLimits ScheduleLimits => new(MinMinutesAhead, MaxDaysAhead, MaxScheduled, MaxLateHours);
}

/// <summary>The memory file Proton keeps for each person who holds <c>proton_memory:use</c> (docs/proton.md, "The memory file").</summary>
public sealed class ProtonMemoryFileOptions
{
    /// <summary>Off: nothing is read or saved, and the files already on disk are left as they are.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// The folder the files are kept in, relative to the app's content root unless absolute. Empty (the default): a
    /// <c>proton-memory</c> folder inside the file storage's root, so it is on the same volume. Never a served folder.
    /// </summary>
    public string RootPath { get; init; } = string.Empty;
}
