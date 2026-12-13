namespace TNO.TemplateEngine.Models.Notifications;

/// <summary>
/// NotificationEngineLiveAlertModel class, the model of a live keyword alert notification template.
/// In the template, @Content is the LiveAlertModel.
/// </summary>
public class NotificationEngineLiveAlertModel : BaseTemplateModel<LiveAlertModel>
{
    #region Constructors
    public NotificationEngineLiveAlertModel()
        : base(new())
    {
    }

    public NotificationEngineLiveAlertModel(LiveAlertModel alert)
        : base(alert)
    {
    }
    #endregion
}
