namespace ID_Indetails.api.DTO.Request.Execution;

/// <summary><c>?ids=1&amp;ids=2</c>: the sites shown, typically one page of the project list.</summary>
public sealed record SiteSummaryQuery
{
    public long[] Ids { get; init; } = [];
}

/// <summary>What happened on site, in the writer's words, a voice note, photos, or any of them together.</summary>
public sealed record SaveSiteLogRequest
{
    public string Body { get; init; } = string.Empty;

    /// <summary>The writer's own upload from <c>POST /api/files/voice</c>. On a change: null removes the voice note, the same id keeps it.</summary>
    public long? VoiceFileId { get; init; }

    /// <summary>
    /// Up to 10 photos, in order: the writer's own uploads from <c>POST /api/files</c>, or the log's photos already. On a
    /// change the list replaces them, and null keeps them as they are; a new log with null has none.
    /// </summary>
    public IReadOnlyList<long>? PhotoIds { get; init; }
}

/// <summary>Daily logs, newest first. Days are company days, both inclusive.</summary>
/// <summary>Which page of someone's recent records to show.</summary>
public sealed record SiteRecordsQuery
{
    public int RecentPage { get; init; } = 1;

    public int RecentPageSize { get; init; } = 20;
}

public sealed record SiteLogListQuery
{
    /// <summary>Everyone's list only: one person's logs.</summary>
    public long? UserId { get; init; }

    public long? ProjectId { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary>Words of the log or the site's title.</summary>
    public string? Search { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 25;
}
