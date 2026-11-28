namespace TNO.API.Models.Live;

/// <summary>
/// LiveTranscriptModel class, one line of a live event's transcript.
/// </summary>
public class LiveTranscriptModel
{
    #region Properties
    public long Id { get; set; }

    public int LiveEventId { get; set; }

    public int Sequence { get; set; }

    public DateTime StartedOn { get; set; }

    public long OffsetMs { get; set; }

    public long DurationMs { get; set; }

    public string Text { get; set; } = "";

    public float? Confidence { get; set; }

    /// <summary>
    /// get/set - Whether this is partial text of the line still being recognized.
    /// </summary>
    public bool IsInterim { get; set; }
    #endregion

    #region Constructors
    public LiveTranscriptModel() { }

    public LiveTranscriptModel(Entities.LiveTranscript entity)
    {
        this.Id = entity.Id;
        this.LiveEventId = entity.LiveEventId;
        this.Sequence = entity.Sequence;
        this.StartedOn = entity.StartedOn;
        this.OffsetMs = entity.OffsetMs;
        this.DurationMs = entity.DurationMs;
        this.Text = entity.Text;
        this.Confidence = entity.Confidence;
    }
    #endregion

    #region Methods
    public Entities.LiveTranscript ToEntity()
    {
        return new Entities.LiveTranscript(this.LiveEventId, this.Sequence, this.StartedOn, this.Text.Trim())
        {
            OffsetMs = this.OffsetMs,
            DurationMs = this.DurationMs,
            Confidence = this.Confidence,
        };
    }
    #endregion
}
