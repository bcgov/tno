using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TNO.Entities;

/// <summary>
/// LiveTranscript class, provides a DB model for one final line of a live event's transcript.
/// </summary>
[Table("live_transcript")]
public class LiveTranscript : AuditColumns
{
    #region Properties
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("live_event_id")]
    public int LiveEventId { get; set; }

    public virtual LiveEvent? LiveEvent { get; set; }

    /// <summary>
    /// get/set - Order of the line within the event; unique per event.
    /// </summary>
    [Column("sequence")]
    public int Sequence { get; set; }

    /// <summary>
    /// get/set - Wall-clock time the speech started.
    /// </summary>
    [Column("started_on")]
    public DateTime StartedOn { get; set; }

    /// <summary>
    /// get/set - Milliseconds from the start of the event's audio.
    /// </summary>
    [Column("offset_ms")]
    public long OffsetMs { get; set; }

    [Column("duration_ms")]
    public long DurationMs { get; set; }

    [Column("text")]
    public string Text { get; set; } = "";

    [Column("confidence")]
    public float? Confidence { get; set; }
    #endregion

    #region Constructors
    protected LiveTranscript() : base() { }

    public LiveTranscript(int liveEventId, int sequence, DateTime startedOn, string text)
    {
        this.LiveEventId = liveEventId;
        this.Sequence = sequence;
        this.StartedOn = startedOn;
        this.Text = text;
    }
    #endregion
}
