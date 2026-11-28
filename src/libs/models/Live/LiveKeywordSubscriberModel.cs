namespace TNO.API.Models.Live;

/// <summary>
/// LiveKeywordSubscriberModel class, a user who receives a keyword group's alerts.
/// </summary>
public class LiveKeywordSubscriberModel
{
    public int UserId { get; set; }

    public string Username { get; set; } = "";

    public string DisplayName { get; set; } = "";

    public string Email { get; set; } = "";

    public bool IsSubscribed { get; set; }

    public LiveKeywordSubscriberModel() { }

    public LiveKeywordSubscriberModel(Entities.UserNotification entity)
    {
        this.UserId = entity.UserId;
        this.Username = entity.User?.Username ?? "";
        this.DisplayName = entity.User?.DisplayName ?? "";
        this.Email = entity.User?.Email ?? "";
        this.IsSubscribed = entity.IsSubscribed;
    }

    /// <summary>
    /// Creates a new instance of a LiveKeywordSubscriberModel object for a user who is not subscribed.
    /// </summary>
    /// <param name="user"></param>
    public LiveKeywordSubscriberModel(Entities.User user)
    {
        this.UserId = user.Id;
        this.Username = user.Username;
        this.DisplayName = user.DisplayName;
        this.Email = user.Email;
    }
}
