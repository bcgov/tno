using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.API.Models.Settings;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.DAL.Extensions;
using TNO.Elastic;
using TNO.Entities;
using TNO.Models.Filters;

namespace TNO.DAL.Services;

public class NotificationService : BaseService<Notification, int>, INotificationService
{
    #region Variables
    private readonly ITNOElasticClient _elasticClient;
    private readonly ElasticOptions _elasticOptions;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly ISettingService _settingService;
    private const string TopStoryLastRunOn = "TopStoryLastRunOn";
    private const string TopStoryLastRunOnDescription = "The Top Stories Notification last run on time (UTC time).";
    private const string ActionTopStoryName = "Top Story";
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a NotificationService object, initializes with specified parameters.
    /// </summary>
    /// <param name="elasticClient"></param>
    /// <param name="elasticOptions"></param>
    /// <param name="serializerOptions"></param>
    /// <param name="dbContext"></param>
    /// <param name="principal"></param>
    /// <param name="serviceProvider"></param>
    /// <param name="logger"></param>
    public NotificationService(
        ITNOElasticClient elasticClient,
        IOptions<ElasticOptions> elasticOptions,
        IOptions<JsonSerializerOptions> serializerOptions,
        TNOContext dbContext,
        ClaimsPrincipal principal,
        IServiceProvider serviceProvider,
        ILogger<NotificationService> logger,
        ISettingService settingService) : base(dbContext, principal, serviceProvider, logger)
    {
        _elasticClient = elasticClient;
        _elasticOptions = elasticOptions.Value;
        _serializerOptions = serializerOptions.Value;
        _settingService = settingService;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Search for all notifications that match the filter.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    public IEnumerable<Notification> Find(NotificationFilter filter)
    {
        var query = this.Context.Notifications
            .AsNoTracking()
            .Include(n => n.Template)
            .Include(n => n.SubscribersManyToMany).ThenInclude(s => s.User)
            .AsQueryable();

        if (filter.AlertOnIndex.HasValue)
            query = query.Where(n => n.AlertOnIndex == filter.AlertOnIndex);
        if (filter.NotificationType.HasValue)
            query = query.Where(n => n.NotificationType == filter.NotificationType);
        if (filter.OwnerId.HasValue)
            query = query.Where(n => n.OwnerId == filter.OwnerId.Value);
        if (filter.SubscriberUserId.HasValue)
            query = query.Where(n => n.SubscribersManyToMany.Any(ns => ns.IsSubscribed && ns.UserId == filter.SubscriberUserId.Value));
        if (filter.IsEnabled.HasValue)
            query = query.Where(n => n.IsEnabled == filter.IsEnabled);
        if (filter.Ids?.Any() == true)
            query = query.Where(n => filter.Ids.Contains(n.Id));

        if (filter.Sort?.Any() == true)
        {
            query = query.OrderByProperty(filter.Sort.First());
            foreach (var sort in filter.Sort.Skip(1))
            {
                query = query.ThenByProperty(sort);
            }
        }
        else
            query = query.OrderBy(u => u.Name);

        if (filter.Page.HasValue && filter.Quantity.HasValue)
        {
            var skip = (filter.Page.Value - 1) * filter.Quantity.Value;
            query = query
                .Skip(skip)
                .Take(filter.Quantity.Value);
        }

        return query.ToArray();
    }

    /// <summary>
    /// Find the notification for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public override Notification? FindById(int id)
    {
        return this.Context.Notifications
            .Include(n => n.Template)
            .Include(n => n.SubscribersManyToMany).ThenInclude(s => s.User)
            .FirstOrDefault(n => n.Id == id);
    }

    /// <summary>
    /// Provides a simple way to allow the caller to decide which includes are required.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="include"></param>
    /// <returns></returns>
    public Notification? FindById(int id, Func<IQueryable<Notification>, IQueryable<Notification>>? include, bool asNoTracking = true)
    {
        IQueryable<Notification> query = this.Context.Notifications;

        if (asNoTracking)
            query = query.AsNoTracking();

        if (include != null)
        {
            query = include(query);
        }

        return query.FirstOrDefault(u => u.Id == id);
    }

    /// <summary>
    /// Find the notification for the specified 'name'.
    /// </summary>
    /// <param name="name"></param>
    /// <param name="include"></param>
    /// <returns></returns>
    public Notification? FindByName(string name, Func<IQueryable<Notification>, IQueryable<Notification>>? include = null, bool asNoTracking = true)
    {
        IQueryable<Notification> query = this.Context.Notifications;

        if (asNoTracking)
            query = query.AsNoTracking();

        if (include != null)
        {
            query = include(query);
        }

        return query.FirstOrDefault(u => u.Name == name);
    }

    /// <summary>
    /// Add the new report to the database.
    /// Add subscribers to the report.
    /// </summary>
    /// <param name="entity"></param>
    /// <returns></returns>
    public override Notification Add(Notification entity)
    {
        this.Context.AddRange(entity.SubscribersManyToMany);

        // Add/Update the report template.
        if (entity.Template != null)
        {
            if (entity.Template.Id == 0)
            {
                // A new template has been provided.
                this.Context.Add(entity.Template);
            }
        }

        return base.Add(entity);
    }

    /// <summary>
    /// Update the notification in the database.
    /// Update subscribers of the notification.
    /// 'entity' must contain every subscriber the client loaded, each with the 'ExpectedVersion' it loaded, plus any it
    /// is adding.  A subscriber the client never loaded, or one that changed since, means the client's copy is stale and
    /// a DbUpdateConcurrencyException is thrown instead of overwriting it.
    /// A subscription row is never deleted by this method, unsubscribing sets 'IsSubscribed' to false.
    /// </summary>
    /// <param name="entity"></param>
    /// <returns></returns>
    /// <exception cref="NoContentException"></exception>
    /// <exception cref="DbUpdateConcurrencyException"></exception>
    public override Notification Update(Notification entity)
    {
        var original = FindById(entity.Id) ?? throw new NoContentException("Entity does not exist");
        var subscribers = this.Context.UserNotifications.Where(ur => ur.NotificationId == entity.Id).ToArray();

        var notLoaded = subscribers.Except(entity.SubscribersManyToMany).FirstOrDefault();
        if (notLoaded != null) throw SubscriptionExtensions.NotLoaded($"Notification ID:{original.Id} subscription for user ID:{notLoaded.UserId}");
        entity.SubscribersManyToMany.ForEach(s =>
        {
            var current = subscribers.FirstOrDefault(rs => rs.UserId == s.UserId);
            current.ThrowIfStale(s.ExpectedVersion, $"Notification ID:{original.Id} subscription for user ID:{s.UserId}");
            if (current == null)
                original.SubscribersManyToMany.Add(s);
            else
            {
                if (current.IsSubscribed != s.IsSubscribed)
                    current.IsSubscribed = s.IsSubscribed;
            }
        });


        // Add/Update the report template.
        if (entity.Template != null)
        {
            if (entity.Template.Id == 0)
            {
                // A new template has been provided.
                this.Context.Add(entity.Template);
                original.Template = entity.Template;
            }
            else
            {
                if (original.Template == null)
                {
                    // A different template has been assigned.
                    if (original.TemplateId == entity.TemplateId)
                        this.Context.Entry(entity.Template).State = EntityState.Modified;
                    else
                        this.Context.Entry(entity.Template).State = EntityState.Added;

                    original.Template = entity.Template;
                }
                else if (original.TemplateId == entity.TemplateId)
                {
                    // Update the existing template.
                    original.Template.Name = entity.Template.Name;
                    original.Template.Description = entity.Template.Description;
                    original.Template.SortOrder = entity.Template.SortOrder;
                    original.Template.IsEnabled = entity.Template.IsEnabled;
                    original.Template.Subject = entity.Template.Subject;
                    original.Template.Body = entity.Template.Body;
                    original.Template.Settings = entity.Template.Settings;
                    original.Template.Version = entity.Template.Version;
                }
                else
                {
                    // A different template is now associated to this report.
                    this.Context.Entry(entity.Template).State = EntityState.Modified;
                    original.Template = entity.Template;
                }
            }
        }

        this.Context.Entry(original).CurrentValues.SetValues(entity);
        this.Context.ResetVersion(original);

        return base.Update(original);
    }

    /// <summary>
    /// Delete the notification and the template if no other notification uses it.
    /// </summary>
    /// <param name="entity"></param>
    public override void Delete(Notification entity)
    {
        // If the template isn't being used by anything else, delete it.
        var isTemplateUsed = this.Context.Notifications.Any(nt => nt.Id != entity.Id && nt.TemplateId == entity.TemplateId);
        if (!isTemplateUsed)
        {
            var template = this.Context.NotificationTemplates.Find(entity.TemplateId);
            if (template != null)
                this.Context.Remove(template);
        }

        base.Delete(entity);
    }

    /// <summary>
    /// Unsubscribe this user from all notifications.
    /// </summary>
    /// <param name="userId"></param>
    /// <returns></returns>
    public async Task<int> Unsubscribe(int userId)
    {
        var saveChanges = false;
        var notifications = this.Context.UserNotifications.Where(x => x.UserId == userId);
        notifications.ForEach(s =>
        {
            if (s.IsSubscribed)
            {
                s.IsSubscribed = !s.IsSubscribed;
                if (!saveChanges) saveChanges = true;
            }
        });
        return saveChanges ? await Context.SaveChangesAsync() : await Task.FromResult(0);
    }

    /// <summary>
    /// Find the last notification instance created for the specified 'notificationId' and 'ownerId'.
    /// </summary>
    /// <param name="notificationId"></param>
    /// <param name="ownerId"></param>
    /// <returns></returns>
    private NotificationInstance? GetPreviousNotificationInstance(int notificationId, int? ownerId)
    {
        return this.Context.NotificationInstances
            .OrderByDescending(i => i.Id)
            .Where(i => i.NotificationId == notificationId &&
                i.OwnerId == ownerId)
            .FirstOrDefault();
    }

    /// <summary>
    /// Make a request to Elasticsearch to find content for the specified 'notification'.
    /// </summary>
    /// <param name="notification"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    public async Task<Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>> FindContentWithElasticsearchAsync(Notification notification, int? requestorId)
    {
        var filter = JsonSerializer.Deserialize<FilterSettingsModel>(notification.Settings.ToJson(), _serializerOptions) ?? new();

        var ownerId = requestorId ?? notification.OwnerId; // TODO: Handle users generating instances for a notifications they do not own.

        var defaultIndex = filter.SearchUnpublished ? _elasticOptions.ContentIndex : _elasticOptions.PublishedIndex;
        var query = notification.Query;
        var topStoryLastRunOnSetting = _settingService.FindByName(TopStoryLastRunOn);

        // Fetch all notifications within the offset of the requested notification filter.
        // Need to identify all content already notified by this notification so that we don't resend.
        var settings = JsonSerializer.Deserialize<FilterSettingsModel>(notification.Settings, _serializerOptions);
        if (settings != null && (settings.DateOffset.HasValue || settings.StartDate.HasValue))
        {
            var statuses = new[] { NotificationStatus.Pending, NotificationStatus.Accepted, NotificationStatus.Completed };
            var dateOffset = settings.DateOffset.HasValue ? DateTime.UtcNow.AddDays(-1 * settings.DateOffset.Value) : (DateTime?)null;
            var sentNotificationContentIds = this.Context.NotificationInstances.Where(ni => ni.NotificationId == notification.Id
                && (ownerId == null || ni.OwnerId == ownerId)
                && statuses.Contains(ni.Status)
                && ni.SentOn != null
                && (dateOffset == null || ni.SentOn >= dateOffset)
                && (settings.StartDate == null | ni.SentOn >= settings.StartDate)
                && ni.ContentId != null)
                .Select(ni => ni.ContentId!.Value).Distinct().ToArray();

            // Only apply the incremental "since last run" narrowing when the setting holds a valid
            // date. An empty or malformed value (e.g. cleared to reset the pointer) is treated as
            // "no last run", so the query is not narrowed and the setting self-heals to 'now' below.
            if (topStoryLastRunOnSetting != null
                && !string.IsNullOrWhiteSpace(topStoryLastRunOnSetting.Value)
                && DateTime.TryParse(topStoryLastRunOnSetting.Value, out var parsedLastRunOn))
            {
                var lastRunOnTime = DateTime.SpecifyKind(parsedLastRunOn, DateTimeKind.Utc);
                var topStoryActionId = this.Context.Actions.Where(x => x.Name == ActionTopStoryName).FirstOrDefault()?.Id;
                var actionContentIds = this.Context.ContentActions.Where(ca => ca.ActionId == topStoryActionId
                    && !string.IsNullOrEmpty(ca.Value) && ca.Value.ToLower() == "true"
                    && ca.UpdatedOn > lastRunOnTime)
                    .Select(ca => ca.ContentId).Distinct().ToArray();

                DateTime localLastRunOn = parsedLastRunOn.ToLocalTime();
                query = query.IncludeOnlyLatestPostedAndContentIds(actionContentIds, localLastRunOn);
            }

            if (sentNotificationContentIds.Any())
                query = query.AddExcludeContent(sentNotificationContentIds);
        }

        var results = await _elasticClient.SearchAsync<API.Areas.Services.Models.Content.ContentModel>(defaultIndex, query);

        // Advance the incremental last-run pointer only when the search found content. An empty
        // attempt must stay retryable - advancing unconditionally burns the increment, so stories
        // assigned since the previous run could never be sent by a later attempt.
        if (results.Hits.Hits.Any())
        {
            if (topStoryLastRunOnSetting == null)
            {
                var newSetting = new Setting(TopStoryLastRunOn, DateTime.Now.ToUniversalTime().ToString());
                newSetting.Description = TopStoryLastRunOnDescription;
                _settingService.AddAndSave(newSetting);
            }
            else
            {
                topStoryLastRunOnSetting.Value = DateTime.Now.ToUniversalTime().ToString();
                _settingService.UpdateAndSave(topStoryLastRunOnSetting);
            }
        }
        return results;
    }

    /// <summary>
    /// Subscribe the user to the content so that they receive the specified notification.
    /// </summary>
    /// <param name="userId"></param>
    /// <param name="contentId"></param>
    public void SubscriberUserToContent(int userId, long contentId)
    {
        var userContentNotifications = this.Context.UserContentNotifications.Where(ucn => ucn.UserId == userId && ucn.ContentId == contentId).Any();
        if (!userContentNotifications)
        {
            this.Context.Add(new UserContentNotification(userId, contentId, true));
            this.Context.CommitTransaction();
        }
    }

    /// <summary>
    /// Get notifications based on the filter for the dashboard.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    public IEnumerable<NotificationInstance> GetDashboard(DashboardFilter filter)
    {
        var query = this.Context.NotificationInstances
            .AsNoTracking()
            .Include(r => r.Notification)
            .Include(r => r.Notification).ThenInclude(r => r!.Owner)
            .Include(r => r.Notification).ThenInclude(r => r!.SubscribersManyToMany).ThenInclude(u => u.User)
            .AsQueryable();

        if (filter.NotificationId.HasValue)
            query = query.Where(r => r.NotificationId == filter.NotificationId.Value);
        if (filter.IsEnabled.HasValue)
            query = query.Where(r => r.Notification!.IsEnabled == filter.IsEnabled.Value);
        if (filter.IsPublic.HasValue)
            query = query.Where(r => r.Notification!.IsPublic == filter.IsPublic.Value);
        if (!String.IsNullOrWhiteSpace(filter.Name))
            query = query.Where(c => EF.Functions.Like(c.Notification!.Name.ToLower(), $"%{filter.Name.ToLower()}%"));
        if (!String.IsNullOrWhiteSpace(filter.Keyword))
            query = query.Where(c =>
                EF.Functions.Like(c.Notification!.Name.ToLower(), $"%{filter.Keyword.ToLower()}%") ||
                EF.Functions.Like(c.Subject!.ToLower(), $"%{filter.Keyword.ToLower()}%") ||
                EF.Functions.Like(c.Notification.Owner!.Username.ToLower(), $"%{filter.Keyword.ToLower()}%") ||
                EF.Functions.Like(c.Notification.Owner!.Email.ToLower(), $"%{filter.Keyword.ToLower()}%") ||
                EF.Functions.Like(c.Notification.Owner!.PreferredEmail.ToLower(), $"%{filter.Keyword.ToLower()}%") ||
                EF.Functions.Like(c.Notification.Owner!.FirstName.ToLower(), $"%{filter.Keyword.ToLower()}%") ||
                EF.Functions.Like(c.Notification.Owner!.LastName.ToLower(), $"%{filter.Keyword.ToLower()}%")
                );
        if (filter.OwnerId.HasValue)
            query = query.Where(r => r.OwnerId == filter.OwnerId.Value);
        if (filter.StartDate.HasValue && filter.EndDate.HasValue)
            query = query.Where(i => i.SentOn >= filter.StartDate.Value.ToUniversalTime() && i.SentOn < filter.EndDate.Value.ToUniversalTime());
        else if (filter.StartDate.HasValue)
            query = query.Where(i => i.SentOn >= filter.StartDate.Value.ToUniversalTime());
        else if (filter.EndDate.HasValue)
            query = query.Where(i => i.SentOn < filter.EndDate.Value.ToUniversalTime());
        if (filter.NotificationStatus?.Any() == true)
            query = query.Where(i => filter.NotificationStatus.Contains(i.Status));

        var page = filter.Page ?? 1;
        var quantity = filter.Quantity ?? 10;
        var skip = (page - 1) * quantity;
        var notifications = query
            .OrderBy(r => r.Notification!.Name)
            .Skip(skip)
            .Take(quantity)
            .ToArray();

        return notifications;
    }

    /// <summary>
    /// Get all CHES message Ids for notifications at the specified 'status' and that were sent on or after 'cutOff' date and time.
    /// </summary>
    /// <param name="status"></param>
    /// <param name="cutOff"></param>
    /// <returns></returns>
    public IEnumerable<API.Areas.Services.Models.Notification.ChesNotificationMessagesModel> GetChesMessageIds(NotificationStatus status, DateTime cutOff)
    {
        var notifications = this.Context.NotificationInstances.Where(r => r.Status == status && r.SentOn >= cutOff)
            .Select(r => new { r.NotificationId, InstanceId = r.Id, r.SentOn, r.Response }).ToArray();

        var messages = new List<API.Areas.Services.Models.Notification.ChesNotificationMessagesModel>();

        foreach (var notification in notifications)
        {
            var response = JsonSerializer.Deserialize<Ches.Models.EmailResponseModel>(notification.Response.ToJson(), _serializerOptions);
            var messageIds = response?.Messages.Select(m => m.MessageId).ToArray() ?? [];
            messages.Add(new API.Areas.Services.Models.Notification.ChesNotificationMessagesModel()
            {
                NotificationId = notification.NotificationId,
                InstanceId = notification.InstanceId,
                SentOn = notification.SentOn,
                Status = status,
                MessageIds = messageIds,
            });
        }

        return messages;
    }
    #endregion
}
