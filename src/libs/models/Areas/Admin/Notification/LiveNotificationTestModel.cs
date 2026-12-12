namespace TNO.API.Areas.Admin.Models.Notification;

/// <summary>
/// LiveNotificationTestModel class, provides a model to preview or send a test of a live keyword group's notification,
/// either for one of the group's past alerts or for sample data.
/// </summary>
public class LiveNotificationTestModel
{
    #region Properties
    /// <summary>
    /// get/set - The notification to preview, with unsaved changes (e.g. to its template). Not used to send a test email,
    /// which uses the saved notification.
    /// </summary>
    public NotificationModel? Notification { get; set; }

    /// <summary>
    /// get/set - One of the group's past alerts to use. When not set the sample data is used.
    /// </summary>
    public long? LiveKeywordAlertId { get; set; }

    /// <summary>
    /// get/set - Sample data: the event name.
    /// </summary>
    public string EventName { get; set; } = "";

    /// <summary>
    /// get/set - Sample data: the keyword that matched.
    /// </summary>
    public string Keyword { get; set; } = "";

    /// <summary>
    /// get/set - Sample data: the transcript excerpt.
    /// </summary>
    public string Excerpt { get; set; } = "";
    #endregion
}
