using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TNO.Entities;

/// <summary>
/// LiveKeywordAlert class, provides a DB model for the first match of a keyword group during a live event.
/// There is at most one per group and event, which is what limits a group to one notification per event.
/// </summary>
[Table("live_keyword_alert")]
public class LiveKeywordAlert : AuditColumns
{
    #region Properties
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("live_keyword_group_id")]
    public int LiveKeywordGroupId { get; set; }

    public virtual LiveKeywordGroup? LiveKeywordGroup { get; set; }

    [Column("live_event_id")]
    public int LiveEventId { get; set; }

    public virtual LiveEvent? LiveEvent { get; set; }

    [Column("live_transcript_id")]
    public long LiveTranscriptId { get; set; }

    public virtual LiveTranscript? LiveTranscript { get; set; }

    /// <summary>
    /// get/set - The keyword that matched.
    /// </summary>
    [Column("keyword")]
    public string Keyword { get; set; } = "";

    /// <summary>
    /// get/set - The transcript excerpt included in the notification.
    /// </summary>
    [Column("excerpt")]
    public string Excerpt { get; set; } = "";
    #endregion

    #region Constructors
    protected LiveKeywordAlert() : base() { }

    public LiveKeywordAlert(int liveKeywordGroupId, int liveEventId, long liveTranscriptId, string keyword, string excerpt)
    {
        this.LiveKeywordGroupId = liveKeywordGroupId;
        this.LiveEventId = liveEventId;
        this.LiveTranscriptId = liveTranscriptId;
        this.Keyword = keyword;
        this.Excerpt = excerpt;
    }
    #endregion
}
