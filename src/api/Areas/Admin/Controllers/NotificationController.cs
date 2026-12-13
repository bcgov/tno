using System.Net;
using System.Net.Mime;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Admin.Models.Notification;
using TNO.API.Areas.Admin.Models.NotificationInstance;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.API.Models;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.DAL.Services;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Keycloak;
using TNO.Models.Filters;
using TNO.TemplateEngine.Models.Notifications;

namespace TNO.API.Areas.Admin.Controllers;

/// <summary>
/// NotificationController class, provides Notification endpoints for the api.
/// </summary>
[ClientRoleAuthorize(ClientRole.Administrator)]
[ApiController]
[Area("admin")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/notifications")]
[Route("api/[area]/notifications")]
[Route("v{version:apiVersion}/[area]/notifications")]
[Route("[area]/notifications")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public class NotificationController : ControllerBase
{
    #region Variables
    private readonly INotificationService _notificationService;
    private readonly IContentService _contentService;
    private readonly IUserService _userService;
    private readonly INotificationHelper _notificationHelper;
    private readonly IKafkaMessenger _kafkaProducer;
    private readonly KafkaOptions _kafkaOptions;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly Helpers.WatchSubscriptionChange _watch;
    private readonly ILiveKeywordGroupService _liveKeywordGroupService;
    private readonly ILiveKeywordAlertService _liveKeywordAlertService;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a NotificationController object, initializes with specified parameters.
    /// </summary>
    /// <param name="notificationService"></param>
    /// <param name="contentService"></param>
    /// <param name="userService"></param>
    /// <param name="notificationHelper"></param>
    /// <param name="kafkaProducer"></param>
    /// <param name="kafkaOptions"></param>
    /// <param name="watch"></param>
    /// <param name="liveKeywordGroupService"></param>
    /// <param name="liveKeywordAlertService"></param>
    /// <param name="serializerOptions"></param>
    public NotificationController(
        INotificationService notificationService,
        IContentService contentService,
        IUserService userService,
        INotificationHelper notificationHelper,
        IKafkaMessenger kafkaProducer,
        IOptions<KafkaOptions> kafkaOptions,
        Helpers.WatchSubscriptionChange watch,
        ILiveKeywordGroupService liveKeywordGroupService,
        ILiveKeywordAlertService liveKeywordAlertService,
        IOptions<JsonSerializerOptions> serializerOptions)
    {
        _liveKeywordGroupService = liveKeywordGroupService;
        _liveKeywordAlertService = liveKeywordAlertService;
        _notificationService = notificationService;
        _contentService = contentService;
        _userService = userService;
        _notificationHelper = notificationHelper;
        _kafkaProducer = kafkaProducer;
        _kafkaOptions = kafkaOptions.Value;
        _watch = watch;
        _serializerOptions = serializerOptions.Value;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// Find all notifications for the specified query filter.
    /// </summary>
    /// <returns></returns>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<NotificationModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public IActionResult Find()
    {
        var uri = new Uri(this.Request.GetDisplayUrl());
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        var results = _notificationService.Find(new NotificationFilter(query));
        return new JsonResult(results.Select(ds => new NotificationModel(ds, _serializerOptions)));
    }

    /// <summary>
    /// Find notification for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public IActionResult FindById(int id)
    {
        var result = _notificationService.FindById(id) ?? throw new NoContentException();
        return new JsonResult(ToModel(result));
    }

    /// <summary>
    /// Add notification.
    /// Return 400 Bad Request if a notification with the same name already exists.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.Created)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public IActionResult Add([FromBody] NotificationModel model)
    {
        // Don't allow duplicate names.
        var existing = _notificationService.FindByName(model.Name);
        if (existing != null) throw new BadRequestException($"A notification with the name [{model.Name}] already exists.");

        var result = _notificationService.AddAndSave(model.ToEntity(_serializerOptions, true));
        result = _notificationService.FindById(result.Id) ?? throw new NoContentException();
        return CreatedAtAction(nameof(FindById), new { id = result.Id }, new NotificationModel(result, _serializerOptions));
    }

    /// <summary>
    /// Update notification for the specified 'id'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public async Task<IActionResult> UpdateAsync([FromBody] NotificationModel model)
    {
        var group = _liveKeywordGroupService.FindByNotificationId(model.Id);
        if (group != null) PrepareLiveKeywordNotification(model, group);

        var notification = model.ToEntity(_serializerOptions, true);
        await _watch.AlertNotificationSubscriptionChangedAsync(notification, this.User, "API Admin Notification Controller Update endpoint.");
        var result = _notificationService.UpdateAndSave(notification);

        // The group's name and on/off were copied to the notification above, so saving the group leaves the notification unchanged.
        if (group != null && model.LiveKeywordGroup != null)
            _liveKeywordGroupService.UpdateGroup(group.Id, model.LiveKeywordGroup.Name.Trim(), model.LiveKeywordGroup.Description, model.LiveKeywordGroup.Keywords, model.IsEnabled, model.LiveKeywordGroup.Version ?? 0, model.OwnerId, model.LiveKeywordGroup.Color);

        result = _notificationService.FindById(result.Id) ?? throw new NoContentException();
        return new JsonResult(ToModel(result));
    }

    /// <summary>
    /// Delete notification for the specified 'id'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public IActionResult Delete([FromBody] NotificationModel model)
    {
        // A keyword group's notification is deleted with its group.
        var group = _liveKeywordGroupService.FindByNotificationId(model.Id);
        if (group != null) _liveKeywordGroupService.DeleteGroup(group.Id);
        else _notificationService.DeleteAndSave(model.ToEntity(_serializerOptions));
        return new JsonResult(model);
    }

    /// <summary>
    /// Execute the notification template and generate the results for previewing.
    /// </summary>
    /// <param name="model"></param>
    /// <param name="contentId"></param>
    /// <returns></returns>
    [HttpPost("{id}/preview/{contentId}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationResultModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public async Task<IActionResult> Preview(long contentId, [FromBody] NotificationModel model)
    {
        var content = _contentService.FindById(contentId) ?? throw new NoContentException();
        var notification = new Areas.Services.Models.Notification.NotificationModel(model.ToEntity(_serializerOptions, true), _serializerOptions);
        var contentModel = new TNO.TemplateEngine.Models.ContentModel(content);
        var result = await _notificationHelper.GenerateNotificationAsync(notification, contentModel, true);
        return new JsonResult(result);
    }

    /// <summary>
    /// Send the notification to the specified email address.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="contentId"></param>
    /// <param name="to"></param>
    /// <returns></returns>
    [HttpPost("{id}/send")]
    [HttpPost("{id}/send/{contentId}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public async Task<IActionResult> SendToAsync(int id, long? contentId, string to)
    {
        var notification = _notificationService.FindById(id) ?? throw new NoContentException();

        var username = User.GetUsername() ?? throw new NotAuthorizedException("Username is missing");
        var user = _userService.FindByUsername(username) ?? throw new NotAuthorizedException($"User [{username}] does not exist");

        var request = new NotificationRequestModel(NotificationDestination.NotificationService, new { })
        {
            NotificationId = notification.Id,
            ContentId = contentId,
            RequestorId = user.Id,
            To = to,
            IsPreview = true,
            IgnoreValidation = true,
        };
        await _kafkaProducer.SendMessageAsync(_kafkaOptions.NotificationTopic, request);
        return new JsonResult(new NotificationModel(notification, _serializerOptions));
    }

    /// <summary>
    /// Up to 20 users whose name, username or email contains the keyword, to pick a live keyword group's owner from.
    /// </summary>
    /// <param name="keyword"></param>
    /// <returns></returns>
    [HttpGet("live/users")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<TNO.API.Models.Live.LiveKeywordSubscriberModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public IActionResult FindLiveUsers([FromQuery] string? keyword = null)
    {
        return new JsonResult(_liveKeywordGroupService.SearchUsers(keyword, 20).Select(u => new TNO.API.Models.Live.LiveKeywordSubscriberModel(u)));
    }

    /// <summary>
    /// The most recent alerts of the live keyword group that owns the notification, to preview or test it with.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("{id}/live/alerts")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<TNO.API.Models.Live.LiveKeywordAlertModel>), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public IActionResult FindLiveAlerts(int id)
    {
        var group = FindLiveKeywordGroup(id);
        return new JsonResult(_liveKeywordAlertService.FindForGroup(group.Id, 20).Select(a => new TNO.API.Models.Live.LiveKeywordAlertModel(a)));
    }

    /// <summary>
    /// Execute a live keyword group's notification template, with its unsaved changes, for one of the group's alerts or sample data.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("{id}/live/preview")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationResultModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public async Task<IActionResult> PreviewLiveAsync(int id, [FromBody] LiveNotificationTestModel model)
    {
        var group = FindLiveKeywordGroup(id);
        var saved = _notificationService.FindById(id) ?? throw new NoContentException();
        var notification = model.Notification?.ToEntity(_serializerOptions, true) ?? saved;
        if (notification.Template == null) notification.Template = saved.Template;
        var alert = GetLiveAlert(id, group, model, model.Notification?.LiveKeywordGroup?.Name);
        var result = await _notificationHelper.GenerateLiveAlertAsync(new Areas.Services.Models.Notification.NotificationModel(notification, _serializerOptions), alert, true);
        return new JsonResult(result);
    }

    /// <summary>
    /// Send a test email of a live keyword group's saved notification to the specified email address, for one of the group's alerts or sample data.
    /// The notification service sends it only to 'to', never to the group's subscribers.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="to"></param>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("{id}/live/send")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public async Task<IActionResult> SendLiveAsync(int id, string to, [FromBody] LiveNotificationTestModel model)
    {
        if (String.IsNullOrWhiteSpace(to)) throw new BadRequestException("An email address to send the test to is required");
        var group = FindLiveKeywordGroup(id);
        var notification = _notificationService.FindById(id) ?? throw new NoContentException();
        var alert = GetLiveAlert(id, group, model, null);

        var username = User.GetUsername() ?? throw new NotAuthorizedException("Username is missing");
        var user = _userService.FindByUsername(username) ?? throw new NotAuthorizedException($"User [{username}] does not exist");

        var request = new NotificationRequestModel(NotificationDestination.NotificationService, new { })
        {
            NotificationId = notification.Id,
            LiveKeywordAlertId = alert.Id > 0 ? alert.Id : null,
            LiveKeywordAlert = alert.Id > 0 ? null : alert,
            RequestorId = user.Id,
            To = to.Trim(),
            IsPreview = true,
            IgnoreValidation = true,
        };
        await _kafkaProducer.SendMessageAsync(_kafkaOptions.NotificationTopic, request);
        return new JsonResult(ToModel(notification));
    }

    /// <summary>
    /// Find all notifications for the dashboard that match the filter.
    /// </summary>
    /// <returns></returns>
    [HttpGet("dashboard")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<NotificationInstanceModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public IActionResult Dashboard()
    {
        var uri = new Uri(this.Request.GetDisplayUrl());
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);

        var notifications = _notificationService.GetDashboard(new TNO.Models.Filters.DashboardFilter(query));
        return new JsonResult(notifications.Select(r => new NotificationInstanceModel(r, _serializerOptions)));
    }
    #endregion

    #region Methods
    private NotificationModel ToModel(Entities.Notification notification)
    {
        var group = _liveKeywordGroupService.FindByNotificationId(notification.Id);
        return new NotificationModel(notification, _serializerOptions)
        {
            LiveKeywordGroup = group != null ? new TNO.API.Models.Live.LiveKeywordGroupModel(group) : null,
        };
    }

    private Entities.LiveKeywordGroup FindLiveKeywordGroup(int notificationId)
    {
        return _liveKeywordGroupService.FindByNotificationId(notificationId)
            ?? throw new BadRequestException("The notification does not belong to a live keyword group");
    }

    /// <summary>
    /// A keyword group's notification is saved with its group: its name and owner follow the group's, it keeps the shared
    /// live alert template, and it never runs as a content notification.
    /// </summary>
    /// <param name="model"></param>
    /// <param name="group"></param>
    private void PrepareLiveKeywordNotification(NotificationModel model, Entities.LiveKeywordGroup group)
    {
        var changes = model.LiveKeywordGroup ?? throw new BadRequestException("A keyword group's notification is saved with its keyword group");
        if (String.IsNullOrWhiteSpace(changes.Name)) throw new BadRequestException("The keyword group name is required");
        if (!changes.Keywords.Any(k => !String.IsNullOrWhiteSpace(k))) throw new BadRequestException("A keyword group needs at least one keyword");
        LiveKeywordGroupService.CleanColor(changes.Color);
        // Check the group has not changed before the notification is saved, so a stale form saves neither.
        if ((changes.Version ?? 0) != group.Version) throw new BadRequestException("The keyword group has been changed by someone else. Reload the page and try again.");

        // An administrator can give the group, and its notification, to another user.
        var ownerId = changes.OwnerId > 0 ? changes.OwnerId : group.OwnerId;
        if (ownerId != group.OwnerId && _userService.FindById(ownerId) == null) throw new BadRequestException("The new owner does not exist");

        model.Name = LiveKeywordGroupService.NotificationName(changes.Name.Trim(), ownerId);
        model.OwnerId = ownerId;
        model.TemplateId = group.Notification?.TemplateId ?? model.TemplateId;
        if (model.Template != null && model.Template.Id != model.TemplateId) model.Template = null;
        model.IsPublic = false;
        model.AlertOnIndex = false;
        model.Resend = Entities.ResendOption.Never;
        model.Query = JsonDocument.Parse("{}");
    }

    /// <summary>
    /// One of the group's past alerts, or an alert made of the sample data.
    /// </summary>
    private TNO.API.Models.Live.LiveKeywordAlertModel GetLiveAlert(int notificationId, Entities.LiveKeywordGroup group, LiveNotificationTestModel model, string? groupName)
    {
        if (model.LiveKeywordAlertId.HasValue)
        {
            var alert = _liveKeywordAlertService.FindWithDetails(model.LiveKeywordAlertId.Value);
            if (alert == null || alert.LiveKeywordGroupId != group.Id) throw new BadRequestException("The alert does not belong to this keyword group");
            return new TNO.API.Models.Live.LiveKeywordAlertModel(alert);
        }

        var keyword = String.IsNullOrWhiteSpace(model.Keyword) ? group.Keywords.FirstOrDefault() ?? "keyword" : model.Keyword.Trim();
        return new TNO.API.Models.Live.LiveKeywordAlertModel()
        {
            LiveKeywordGroupId = group.Id,
            LiveKeywordGroupName = String.IsNullOrWhiteSpace(groupName) ? group.Name : groupName.Trim(),
            NotificationId = notificationId,
            LiveEventName = String.IsNullOrWhiteSpace(model.EventName) ? "Sample live event" : model.EventName.Trim(),
            LiveEventStatus = Entities.LiveEventStatus.Live,
            Keyword = keyword,
            Excerpt = String.IsNullOrWhiteSpace(model.Excerpt) ? $"A sample transcript excerpt that mentions {keyword}." : model.Excerpt.Trim(),
            CreatedOn = DateTime.UtcNow,
        };
    }
    #endregion
}
