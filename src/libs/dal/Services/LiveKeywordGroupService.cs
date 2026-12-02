using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TNO.DAL.Extensions;
using TNO.Entities;

namespace TNO.DAL.Services;

/// <summary>
/// LiveKeywordGroupService class, provides a service to manage users' live keyword groups.
/// Each group owns a notification; the notification's subscribers receive the group's alerts.
/// </summary>
public class LiveKeywordGroupService : BaseService<LiveKeywordGroup, int>, ILiveKeywordGroupService
{
    #region Variables
    /// <summary>
    /// The setting that holds the id of the notification template used for live keyword alerts.
    /// </summary>
    public const string TemplateSettingName = "LiveKeywordAlertTemplateId";
    private const string SubscriberRole = "[subscriber]";
    #endregion

    #region Constructors
    public LiveKeywordGroupService(TNOContext dbContext, ClaimsPrincipal principal, IServiceProvider serviceProvider, ILogger<LiveKeywordGroupService> logger) : base(dbContext, principal, serviceProvider, logger)
    {
    }
    #endregion

    #region Methods
    private IQueryable<LiveKeywordGroup> QueryWithSubscribers()
    {
        return this.Context.LiveKeywordGroups
            .Include(g => g.Owner)
            .Include(g => g.Notification).ThenInclude(n => n!.SubscribersManyToMany).ThenInclude(s => s.User);
    }

    public IEnumerable<LiveKeywordGroup> FindForUser(int userId)
    {
        return QueryWithSubscribers()
            .AsNoTracking()
            .Where(g => g.OwnerId == userId || g.Notification!.SubscribersManyToMany.Any(s => s.UserId == userId && s.IsSubscribed))
            .OrderBy(g => g.Name)
            .ToArray();
    }

    public LiveKeywordGroup? FindWithSubscribers(int id)
    {
        return QueryWithSubscribers().AsNoTracking().FirstOrDefault(g => g.Id == id);
    }

    public LiveKeywordGroup? FindByNotificationId(int notificationId)
    {
        return QueryWithSubscribers().AsNoTracking().FirstOrDefault(g => g.NotificationId == notificationId);
    }

    /// <summary>
    /// Every keyword group with its owner and subscribers, for editors.
    /// </summary>
    /// <returns></returns>
    public IEnumerable<LiveKeywordGroup> FindAllWithSubscribers()
    {
        return QueryWithSubscribers()
            .AsNoTracking()
            .OrderBy(g => g.Owner!.DisplayName)
            .ThenBy(g => g.Owner!.Username)
            .ThenBy(g => g.Name)
            .ToArray();
    }

    /// <summary>
    /// A '#rrggbb' color in lower case, or null when none is given.
    /// </summary>
    public static string? CleanColor(string? color)
    {
        if (String.IsNullOrWhiteSpace(color)) return null;
        var value = color.Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9a-f]{6}$")) throw new InvalidOperationException("The color must be in the form '#rrggbb'");
        return value;
    }

    private static string[] CleanKeywords(IEnumerable<string> keywords)
    {
        return keywords
            .Select(k => k.Trim())
            .Where(k => k.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private int GetTemplateId()
    {
        var setting = this.Context.Settings.AsNoTracking().FirstOrDefault(s => s.Name == TemplateSettingName);
        if (setting != null && int.TryParse(setting.Value, out var templateId)) return templateId;
        throw new InvalidOperationException($"The '{TemplateSettingName}' setting is not configured");
    }

    /// <summary>
    /// The name of the notification a keyword group owns, which follows the group's name.
    /// </summary>
    /// <param name="groupName"></param>
    /// <param name="ownerId"></param>
    /// <returns></returns>
    public static string NotificationName(string groupName, int ownerId) => $"Live keywords: {groupName} ({ownerId})";

    public LiveKeywordGroup AddGroup(string name, string description, IEnumerable<string> keywords, bool isEnabled, int ownerId, string? color = null)
    {
        var cleaned = CleanKeywords(keywords);
        var cleanedColor = CleanColor(color) ?? LiveKeywordGroup.DefaultColor;
        if (cleaned.Length == 0) throw new InvalidOperationException("A keyword group needs at least one keyword");

        var notification = new Notification(0, NotificationName(name, ownerId), NotificationType.Email, ownerId, GetTemplateId())
        {
            Description = "Alerts for a live keyword group. Managed from the Live Events page.",
            IsEnabled = isEnabled,
            IsPublic = false,
            AlertOnIndex = false,
            Resend = ResendOption.Never,
        };
        notification.SubscribersManyToMany.Add(new UserNotification(ownerId, 0, true));
        this.Context.Notifications.Add(notification);
        this.Context.SaveChanges();
        this.Context.UpdateCache<Notification>();

        var group = new LiveKeywordGroup(name, ownerId, notification.Id)
        {
            Description = description,
            Keywords = cleaned,
            Color = cleanedColor,
            IsEnabled = isEnabled,
        };
        this.Context.LiveKeywordGroups.Add(group);
        this.Context.SaveChanges();
        return FindWithSubscribers(group.Id)!;
    }

    public LiveKeywordGroup UpdateGroup(int id, string name, string description, IEnumerable<string> keywords, bool isEnabled, long version, int? ownerId = null, string? color = null)
    {
        var cleaned = CleanKeywords(keywords);
        var cleanedColor = CleanColor(color);
        if (cleaned.Length == 0) throw new InvalidOperationException("A keyword group needs at least one keyword");

        var group = this.Context.LiveKeywordGroups.Include(g => g.Notification).FirstOrDefault(g => g.Id == id)
            ?? throw new KeyNotFoundException($"Live keyword group '{id}' does not exist");
        this.Context.Entry(group).Property(g => g.Version).OriginalValue = version;
        group.Name = name;
        group.Description = description;
        group.Keywords = cleaned;
        if (cleanedColor != null) group.Color = cleanedColor;
        group.IsEnabled = isEnabled;
        // A new owner is subscribed to the group; the previous owner keeps their subscription.
        if (ownerId.HasValue && ownerId.Value != group.OwnerId)
        {
            if (!this.Context.Users.Any(u => u.Id == ownerId.Value)) throw new KeyNotFoundException($"User '{ownerId.Value}' does not exist");
            group.OwnerId = ownerId.Value;
            var subscription = this.Context.UserNotifications.FirstOrDefault(un => un.NotificationId == group.NotificationId && un.UserId == ownerId.Value);
            if (subscription == null) this.Context.UserNotifications.Add(new UserNotification(ownerId.Value, group.NotificationId, true));
            else subscription.IsSubscribed = true;
        }
        if (group.Notification != null)
        {
            group.Notification.Name = NotificationName(name, group.OwnerId);
            group.Notification.OwnerId = group.OwnerId;
            group.Notification.IsEnabled = isEnabled;
        }
        this.Context.SaveChanges();
        return FindWithSubscribers(id)!;
    }

    public void DeleteGroup(int id)
    {
        var group = this.Context.LiveKeywordGroups.FirstOrDefault(g => g.Id == id)
            ?? throw new KeyNotFoundException($"Live keyword group '{id}' does not exist");
        var notification = this.Context.Notifications.FirstOrDefault(n => n.Id == group.NotificationId);
        this.Context.LiveKeywordGroups.Remove(group);
        this.Context.SaveChanges();
        if (notification != null)
        {
            this.Context.Notifications.Remove(notification);
            this.Context.SaveChanges();
            this.Context.UpdateCache<Notification>();
        }
    }

    public LiveKeywordGroup UpdateSubscribers(int id, IEnumerable<(int UserId, bool IsSubscribed)> subscribers)
    {
        var group = this.Context.LiveKeywordGroups.AsNoTracking().FirstOrDefault(g => g.Id == id)
            ?? throw new KeyNotFoundException($"Live keyword group '{id}' does not exist");
        var existing = this.Context.UserNotifications.Where(un => un.NotificationId == group.NotificationId).ToDictionary(un => un.UserId);
        foreach (var (userId, isSubscribed) in subscribers)
        {
            if (existing.TryGetValue(userId, out var row))
                row.IsSubscribed = isSubscribed;
            else if (isSubscribed)
                this.Context.UserNotifications.Add(new UserNotification(userId, group.NotificationId, true));
        }
        this.Context.SaveChanges();
        return FindWithSubscribers(id)!;
    }

    public IEnumerable<User> SearchUsers(string? keyword, int quantity, int? colleaguesOfUserId = null)
    {
        var query = this.Context.Users.AsNoTracking().Where(u => !u.IsSystemAccount);
        if (colleaguesOfUserId.HasValue)
        {
            var colleagueIds = this.Context.UserColleagues.Where(c => c.UserId == colleaguesOfUserId.Value).Select(c => c.ColleagueId);
            query = query.Where(u => colleagueIds.Contains(u.Id) && u.IsEnabled && u.Roles.ToLower().Contains(SubscriberRole));
        }
        if (!String.IsNullOrWhiteSpace(keyword))
        {
            var value = $"%{keyword.Trim().ToLower()}%";
            query = query.Where(u => EF.Functions.Like(u.Username.ToLower(), value)
                || EF.Functions.Like(u.Email.ToLower(), value)
                || EF.Functions.Like(u.PreferredEmail.ToLower(), value)
                || EF.Functions.Like(u.DisplayName.ToLower(), value)
                || EF.Functions.Like(u.FirstName.ToLower(), value)
                || EF.Functions.Like(u.LastName.ToLower(), value));
        }
        return query
            .OrderBy(u => u.DisplayName)
            .ThenBy(u => u.Username)
            .Take(Math.Clamp(quantity, 1, 50))
            .ToArray();
    }

    public void EnsureColleague(int userId, int colleagueId)
    {
        if (userId == colleagueId || this.Context.UserColleagues.Any(c => c.UserId == userId && c.ColleagueId == colleagueId)) return;
        this.Context.UserColleagues.Add(new UserColleague(userId, colleagueId));
        this.Context.SaveChanges();
    }

    public bool IsLiveKeywordNotification(int notificationId)
    {
        return this.Context.LiveKeywordGroups.Any(g => g.NotificationId == notificationId);
    }
    #endregion
}
