namespace ID_Indetails.api.Models;

/// <summary>A photo on a daily log, from the writer's own upload; it goes with the log.</summary>
public class SiteLogPhoto
{
    public long SiteLogId { get; set; }

    public long FileId { get; set; }

    /// <summary>Its place among the log's photos, from 0.</summary>
    public int Position { get; set; }

    public SiteLog SiteLog { get; set; } = null!;

    public StoredFile File { get; set; } = null!;
}
