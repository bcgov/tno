using TNO.Entities;

namespace TNO.DAL.Services;

public interface ILiveKeywordGroupService : IBaseService<LiveKeywordGroup, int>
{
    /// <summary>
    /// The groups the user owns or is subscribed to, with their notification's subscribers.
    /// </summary>
    IEnumerable<LiveKeywordGroup> FindForUser(int userId);

    /// <summary>
    /// The group with its notification and subscribers.
    /// </summary>
    LiveKeywordGroup? FindWithSubscribers(int id);

    /// <summary>
    /// The keyword group that owns the notification, with its owner and subscribers, or null when the notification is not a keyword group's.
    /// </summary>
    LiveKeywordGroup? FindByNotificationId(int notificationId);

    IEnumerable<LiveKeywordGroup> FindAllWithSubscribers();

    /// <summary>
    /// Add the group, and the notification that delivers its alerts with the owner subscribed.
    /// </summary>
    LiveKeywordGroup AddGroup(string name, string description, IEnumerable<string> keywords, bool isEnabled, int ownerId, string? color = null);

    /// <summary>
    /// Update the group's name, description, keywords and enabled flag, and keep its notification in step.
    /// A color left out keeps the group's color.
    /// A new owner ('ownerId') is subscribed to the group; the previous owner keeps their subscription.
    /// </summary>
    LiveKeywordGroup UpdateGroup(int id, string name, string description, IEnumerable<string> keywords, bool isEnabled, long version, int? ownerId = null, string? color = null);

    /// <summary>
    /// Delete the group and its notification.
    /// </summary>
    void DeleteGroup(int id);

    /// <summary>
    /// Subscribe or unsubscribe users. Rows are never deleted; unsubscribing sets IsSubscribed to false.
    /// </summary>
    LiveKeywordGroup UpdateSubscribers(int id, IEnumerable<(int UserId, bool IsSubscribed)> subscribers);

    /// <summary>
    /// Whether the notification belongs to a live keyword group.
    /// </summary>
    bool IsLiveKeywordNotification(int notificationId);

    /// <summary>
    /// Find up to 'quantity' users whose name, username or email contains the keyword.
    /// With 'colleaguesOfUserId' only that user's colleagues who are enabled subscribers.
    /// </summary>
    IEnumerable<User> SearchUsers(string? keyword, int quantity, int? colleaguesOfUserId = null);

    /// <summary>
    /// Add the colleague to the user's colleagues, if they are not one already.
    /// </summary>
    void EnsureColleague(int userId, int colleagueId);
}
