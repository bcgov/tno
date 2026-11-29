namespace TNO.TemplateEngine.Models.Notifications;

/// <summary>
/// LiveAlertModel class, what a live keyword alert template can show.
/// </summary>
public class LiveAlertModel
{
    #region Properties
    public long Id { get; set; }

    public int LiveEventId { get; set; }

    /// <summary>
    /// get/set - The live event's name.
    /// </summary>
    public string EventName { get; set; } = "";

    /// <summary>
    /// get/set - The keyword group's name.
    /// </summary>
    public string GroupName { get; set; } = "";

    /// <summary>
    /// get/set - The keyword that matched.
    /// </summary>
    public string Keyword { get; set; } = "";

    /// <summary>
    /// get/set - The transcript excerpt around the match.
    /// </summary>
    public string Excerpt { get; set; } = "";

    /// <summary>
    /// get/set - When the keyword was said.
    /// </summary>
    public DateTime MatchedOn { get; set; }

    /// <summary>
    /// get/set - The link to the event on the Live Events page.
    /// </summary>
    public string LiveEventUrl { get; set; } = "";
    #endregion

    #region Constructors
    public LiveAlertModel() { }

    public LiveAlertModel(API.Models.Live.LiveKeywordAlertModel alert, Uri? subscriberAppUrl)
    {
        this.Id = alert.Id;
        this.LiveEventId = alert.LiveEventId;
        this.EventName = alert.LiveEventName;
        this.GroupName = alert.LiveKeywordGroupName;
        this.Keyword = alert.Keyword;
        this.Excerpt = alert.Excerpt;
        this.MatchedOn = alert.CreatedOn;
        var baseUrl = subscriberAppUrl?.ToString() ?? "/";
        // Sample data for a preview has no event, so it links to the Live Events page.
        this.LiveEventUrl = alert.LiveEventId > 0
            ? $"{baseUrl.TrimEnd('/')}/live-events/{alert.LiveEventId}"
            : $"{baseUrl.TrimEnd('/')}/live-events";
    }
    #endregion
}
