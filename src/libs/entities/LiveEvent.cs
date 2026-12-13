using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace TNO.Entities;

/// <summary>
/// LiveEvent class, provides a DB model for one occurrence of a live audio broadcast (a legislature sitting, a scrum).
/// </summary>
[Table("live_event")]
public class LiveEvent : BaseType<int>
{
    #region Properties
    [Column("live_source_id")]
    public int LiveSourceId { get; set; }

    public virtual LiveSource? LiveSource { get; set; }

    [Column("status")]
    public LiveEventStatus Status { get; set; } = LiveEventStatus.Scheduled;

    [Column("scheduled_start_on")]
    public DateTime? ScheduledStartOn { get; set; }

    [Column("scheduled_end_on")]
    public DateTime? ScheduledEndOn { get; set; }

    [Column("started_on")]
    public DateTime? StartedOn { get; set; }

    [Column("ended_on")]
    public DateTime? EndedOn { get; set; }

    /// <summary>
    /// get/set - Why the event ended (e.g. stopped by editor, silence, maximum duration).
    /// </summary>
    [Column("end_reason")]
    public string EndReason { get; set; } = "";

    /// <summary>
    /// get/set - The source the saved content is assigned to.
    /// </summary>
    [Column("source_id")]
    public int? SourceId { get; set; }

    public virtual Source? Source { get; set; }

    /// <summary>
    /// get/set - The media type the saved content is assigned to.
    /// </summary>
    [Column("media_type_id")]
    public int? MediaTypeId { get; set; }

    public virtual MediaType? MediaType { get; set; }

    /// <summary>
    /// get/set - The license the saved content is assigned to.
    /// </summary>
    [Column("license_id")]
    public int? LicenseId { get; set; }

    public virtual License? License { get; set; }

    /// <summary>
    /// get/set - Whether the recording and transcript are saved as content when the event ends.
    /// </summary>
    [Column("save_as_content")]
    public bool SaveAsContent { get; set; } = true;

    /// <summary>
    /// get/set - The content created from the recording once the event ended.
    /// </summary>
    [Column("content_id")]
    public long? ContentId { get; set; }

    public virtual Content? Content { get; set; }

    /// <summary>
    /// get/set - The recording can be replayed on the Live Events page until this time.
    /// </summary>
    [Column("replay_until")]
    public DateTime? ReplayUntil { get; set; }

    /// <summary>
    /// get/set - Additional settings.
    /// </summary>
    [Column("settings")]
    public JsonDocument Settings { get; set; } = JsonDocument.Parse("{}");

    public virtual List<LiveTranscript> Transcripts { get; } = new List<LiveTranscript>();
    #endregion

    #region Constructors
    protected LiveEvent() : base() { }

    public LiveEvent(string name, int liveSourceId) : base(0, name)
    {
        this.LiveSourceId = liveSourceId;
    }
    #endregion
}
