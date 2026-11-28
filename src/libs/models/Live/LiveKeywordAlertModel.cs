using TNO.Entities;

namespace TNO.API.Models.Live;

/// <summary>
/// LiveKeywordAlertModel class, the first match of a keyword group during a live event.
/// </summary>
public class LiveKeywordAlertModel
{
    #region Properties
    public long Id { get; set; }

    public int LiveKeywordGroupId { get; set; }

    public string LiveKeywordGroupName { get; set; } = "";

    public int NotificationId { get; set; }

    public int LiveEventId { get; set; }

    public string LiveEventName { get; set; } = "";

    public LiveEventStatus LiveEventStatus { get; set; }

    public DateTime? LiveEventEndedOn { get; set; }

    public long LiveTranscriptId { get; set; }

    public string Keyword { get; set; } = "";

    public string Excerpt { get; set; } = "";

    public DateTime CreatedOn { get; set; }
    #endregion

    #region Constructors
    public LiveKeywordAlertModel() { }

    public LiveKeywordAlertModel(Entities.LiveKeywordAlert entity)
    {
        this.Id = entity.Id;
        this.LiveKeywordGroupId = entity.LiveKeywordGroupId;
        this.LiveKeywordGroupName = entity.LiveKeywordGroup?.Name ?? "";
        this.NotificationId = entity.LiveKeywordGroup?.NotificationId ?? 0;
        this.LiveEventId = entity.LiveEventId;
        this.LiveEventName = entity.LiveEvent?.Name ?? "";
        this.LiveEventStatus = entity.LiveEvent?.Status ?? LiveEventStatus.Live;
        this.LiveEventEndedOn = entity.LiveEvent?.EndedOn;
        this.LiveTranscriptId = entity.LiveTranscriptId;
        this.Keyword = entity.Keyword;
        this.Excerpt = entity.Excerpt;
        this.CreatedOn = entity.CreatedOn;
    }
    #endregion
}
