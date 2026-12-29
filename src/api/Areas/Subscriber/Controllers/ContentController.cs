using System.Net;
using System.Net.Mime;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Subscriber.Models;
using TNO.API.Areas.Subscriber.Models.Content;
using TNO.API.Areas.Subscriber.Models.Storage;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.API.Models;
using TNO.API.Models.SignalR;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.Core.Html;
using TNO.Core.Storage;
using TNO.DAL.Config;
using TNO.DAL.Extensions;
using TNO.DAL.Services;
using TNO.Elastic;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Kafka.SignalR;
using TNO.Keycloak;

namespace TNO.API.Areas.Subscriber.Controllers;

/// <summary>
/// ContentController class, provides Content endpoints for the api.
/// </summary>
[ClientRoleAuthorize(ClientRole.Subscriber)]
[ApiController]
[Area("subscriber")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/contents")]
[Route("api/[area]/contents")]
[Route("v{version:apiVersion}/[area]/contents")]
[Route("[area]/contents")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public class ContentController : ControllerBase
{
    #region Variables
    private readonly IContentService _contentService;
    private readonly IFileReferenceService _fileReferenceService;
    private readonly IS3StorageService _s3StorageService;
    private readonly IUserService _userService;
    private readonly IKafkaMessenger _kafkaMessenger;
    private readonly KafkaHubConfig _kafkaHubOptions;
    private readonly StorageOptions _storageOptions;
    private readonly ElasticOptions _elasticOptions;
    private readonly INotificationService _notificationService;
    private readonly KafkaOptions _kafkaOptions;
    private readonly IImpersonationHelper _impersonate;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly ILogger<ContentController> _logger;

    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a ContentController object, initializes with specified parameters.
    /// </summary>
    /// <param name="contentService"></param>
    /// <param name="fileReferenceService"></param>
    /// <param name="userService"></param>
    /// <param name="impersonateHelper"></param>
    /// <param name="kafkaMessenger"></param>
    /// <param name="kafkaHubOptions"></param>
    /// <param name="storageOptions"></param>
    /// <param name="elasticOptions"></param>
    /// <param name="notificationService"></param>
    /// <param name="kafkaOptions"></param>
    /// <param name="serializerOptions"></param>
    /// <param name="s3StorageService"></param>
    /// <param name="logger"></param>
    public ContentController(
        IContentService contentService,
        IFileReferenceService fileReferenceService,
        IUserService userService,
        IImpersonationHelper impersonateHelper,
        IKafkaMessenger kafkaMessenger,
        IOptions<KafkaHubConfig> kafkaHubOptions,
        IOptions<StorageOptions> storageOptions,
        IOptions<ElasticOptions> elasticOptions,
        INotificationService notificationService,
        IOptions<KafkaOptions> kafkaOptions,
        IOptions<JsonSerializerOptions> serializerOptions,
        IS3StorageService s3StorageService,
        ILogger<ContentController> logger)
    {
        _contentService = contentService;
        _fileReferenceService = fileReferenceService;
        _userService = userService;
        _impersonate = impersonateHelper;
        _kafkaMessenger = kafkaMessenger;
        _kafkaHubOptions = kafkaHubOptions.Value;
        _storageOptions = storageOptions.Value;
        _elasticOptions = elasticOptions.Value;
        _notificationService = notificationService;
        _kafkaOptions = kafkaOptions.Value;
        _serializerOptions = serializerOptions.Value;
        _s3StorageService = s3StorageService;
        _logger = logger;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// Find a page of content for the specified Elasticsearch query filter.
    /// </summary>
    /// <param name="filter"></param>
    /// <param name="includeUnpublishedContent"></param>
    /// <returns></returns>
    [HttpPost("search")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public async Task<IActionResult> FindWithElasticsearchAsync([FromBody] JsonDocument filter, [FromQuery] bool includeUnpublishedContent = false)
    {
        // Exclude any content the user is not allowed to search for.
        var user = _impersonate.GetCurrentUser();
        filter = filter.AddExcludeSources(user.SourcesManyToMany.Select(s => s.SourceId));
        filter = filter.AddExcludeMediaTypes(user.MediaTypesManyToMany.Select(s => s.MediaTypeId));

        var result = await _contentService.FindWithElasticsearchAsync(includeUnpublishedContent ? _elasticOptions.ContentIndex : _elasticOptions.PublishedIndex, filter);
        return new JsonResult(result);
    }

    /// <summary>
    /// Validate Elasticsearch query.
    /// </summary>
    /// <param name="filter"></param>
    /// <param name="includeUnpublishedContent"></param>
    /// <param name="fieldNames"></param>
    /// <returns></returns>
    [HttpPost("validate")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public async Task<IActionResult> ValidateElasticsearchQueryAsync([FromBody] JsonDocument filter, [FromQuery] bool includeUnpublishedContent = false,
        [FromQuery] string? fieldNames = "")
    {
        // Exclude any content the user is not allowed to search for.
        var user = _impersonate.GetCurrentUser();
        filter = filter.AddExcludeSources(user.SourcesManyToMany.Select(s => s.SourceId));
        filter = filter.AddExcludeMediaTypes(user.MediaTypesManyToMany.Select(s => s.MediaTypeId));

        var result = await _contentService.ValidateElasticsearchSimpleQueryAsync(includeUnpublishedContent ? _elasticOptions.ContentIndex : _elasticOptions.PublishedIndex, filter, fieldNames);
        return new JsonResult(result);
    }

    /// <summary>
    /// Find content for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ContentModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public IActionResult FindById(long id)
    {
        var result = _contentService.FindById(id) ?? throw new NoContentException();
        return new JsonResult(new ContentModel(result));
    }

    /// <summary>
    /// Find content for the specified 'id' and download the file it references.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpGet("{id}/download")]
    [Produces("application/octet-stream")]
    [ProducesResponseType(typeof(FileStreamResult), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public async Task<IActionResult> DownloadFileAsync(long id)
    {
        var fileReference = _fileReferenceService.FindByContentId(id).FirstOrDefault() ?? throw new NoContentException("File does not exist");
        if (fileReference.IsSyncedToS3 && !string.IsNullOrWhiteSpace(fileReference.S3Path))
        {
            var s3Stream = await _s3StorageService.DownloadFromS3Async(fileReference.S3Path);
            if (s3Stream != null)
                return File(s3Stream, fileReference.ContentType);
        }
        var stream = _fileReferenceService.Download(fileReference, _storageOptions.GetUploadPath());
        return File(stream, fileReference.ContentType);
    }

    /// <summary>
    /// Download the specified file.
    /// Only allow configured file types to be freely downloaded.
    /// This endpoint provides images for emails primarily.
    /// A request for anything else is answered with 404 rather than an exception: the endpoint is
    /// anonymous and linked from emails, so a disallowed type and a stale path are both routine and
    /// would otherwise log a stack trace per request. 404 also declines to tell an anonymous caller
    /// whether the path exists.
    /// The path is resolved under the upload directory; a path that does not stay within it is
    /// answered with 404 as well.
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    [AllowAnonymous]
    [HttpGet("download")]
    [Produces("application/octet-stream")]
    [ProducesResponseType(typeof(FileStreamResult), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public IActionResult AnonymousDownloadFile(string path)
    {
        if (!IsAnonymousDownloadFileType(path))
        {
            _logger.LogDebug("Anonymous download refused for file type: {path}", path);
            return NotFound();
        }

        path = String.IsNullOrWhiteSpace(path) ? "" : HttpUtility.UrlDecode(path).MakeRelativePath();
        var safePath = ResolveUploadPath(path);

        // The file type is checked again on the resolved path, which is the file that is opened.
        if (safePath == null || !IsAnonymousDownloadFileType(safePath) || !safePath.FileExists())
        {
            _logger.LogDebug("Anonymous download requested a file that is not available: {path}", path);
            return NotFound();
        }

        var info = new ItemModel(safePath, true);
        var stream = System.IO.File.OpenRead(safePath);
        return File(stream, contentType: info.MimeType!, fileDownloadName: info.Name, enableRangeProcessing: false);
    }

    /// <summary>
    /// Stream the file for the specified path.
    /// The path is a storage key relative to the upload directory.
    /// A path that is not relative, or that does not stay within the upload directory, is answered with 404.
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    [HttpGet("stream")]
    [ProducesResponseType(typeof(FileStreamResult), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(FileStreamResult), (int)HttpStatusCode.PartialContent)]
    [ProducesResponseType((int)HttpStatusCode.BadRequest)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public async Task<IActionResult> StreamAsync([FromQuery] string path)
    {

        path = string.IsNullOrWhiteSpace(path) ? "" : HttpUtility.UrlDecode(path).MakeRelativePath();

        // The same value is the S3 key and the local path, so it must be relative and stay below the location it is joined to.
        var safePath = StoragePath.IsSafeRelative(path) ? ResolveUploadPath(path) : null;
        if (safePath == null)
        {
            _logger.LogDebug("Stream requested a path that is not within the upload directory: {path}", path);
            return NotFound();
        }

        //find file from s3
        var stream = await _s3StorageService.DownloadFromS3Async(path);
        if (stream != null)
        {
            return File(stream, "application/octet-stream");
        }
        //find file from local
        if (!safePath.FileExists()) throw new NoContentException("File does not exist");

        var info = new ItemModel(safePath);
        var fileStream = System.IO.File.OpenRead(safePath);
        return File(fileStream, info.MimeType!);

    }

    /// <summary>
    /// Add the new content to the database.
    /// Content is added without files: a request that includes file references is answered with 400.
    /// The body and summary, and the body and summary of each version, are saved as the rich text policy returns them.
    /// The headline and byline are saved as given.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ContentModel), (int)HttpStatusCode.Created)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public IActionResult Add([FromBody] ContentModel model)
    {
        // File references are created by the services that store the files, never from a request to add content.
        if (model.FileReferences?.Any() == true)
            return BadRequest(new ErrorResponseModel("Content cannot be added with file references.", ""));

        // Always make the user who created the content the owner.
        var user = _impersonate.GetCurrentUser();
        var newContent = (Entities.Content)model;
        newContent.Body = HtmlPolicy.SanitizeRichText(newContent.Body);
        newContent.Summary = HtmlPolicy.SanitizeRichText(newContent.Summary);
        foreach (var version in newContent.Versions?.Values ?? Enumerable.Empty<Entities.Models.ContentVersion>())
        {
            if (version == null) continue;
            version.Body = HtmlPolicy.SanitizeRichText(version.Body);
            version.Summary = HtmlPolicy.SanitizeRichText(version.Summary);
        }
        newContent.OwnerId = user.Id;
        newContent.PostedOn = DateTime.UtcNow;
        _contentService.RequestIndex(newContent, requestorId: user.Id);
        var content = _contentService.AddAndSave(newContent);

        return CreatedAtAction(nameof(FindById), new { id = content.Id }, new ContentModel(content));
    }

    /// <summary>
    /// Update content for the specified 'id'.
    /// Only allow users to update their own content, or to add/update their own version of the content.
    /// The body and summary, and the body and summary of each version, are saved as the rich text policy returns them.
    /// The headline and byline are saved as given.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ContentModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public async Task<IActionResult> UpdateAsync([FromBody] ContentModel model)
    {
        var user = _impersonate.GetCurrentUser();
        var content = _contentService.FindById(model.Id) ?? throw new NoContentException("Content does not exist");

        model.Body = HtmlPolicy.SanitizeRichText(model.Body);
        model.Summary = HtmlPolicy.SanitizeRichText(model.Summary);
        foreach (var version in model.Versions?.Values ?? Enumerable.Empty<Entities.Models.ContentVersion>())
        {
            if (version == null) continue;
            version.Body = HtmlPolicy.SanitizeRichText(version.Body);
            version.Summary = HtmlPolicy.SanitizeRichText(version.Summary);
        }

        if (content.OwnerId == user.Id)
        {
            // If user owns the content they can update it.
            content.Uid = model.Uid;
            content.SourceUrl = model.SourceUrl;
            content.PublishedOn = model.PublishedOn;
            content.Headline = model.Headline;
            content.Byline = model.Byline;
            content.OtherSource = model.OtherSource;
            content.Section = model.Section;
            content.Edition = model.Edition;
            content.Page = model.Page;
            content.Summary = model.Summary;
            content.Body = model.Body;
            content.Versions = model.Versions;
            foreach (var tonePool in model.TonePools)
            {
                // Update or Add.
                var currentTonePool = content.TonePoolsManyToMany.FirstOrDefault((ctp) => ctp.TonePoolId == tonePool.Id);
                if (currentTonePool == null)
                    content.TonePoolsManyToMany.Add(new Entities.ContentTonePool(tonePool.ContentId, tonePool.Id, tonePool.Value));
                else if (currentTonePool.Value != tonePool.Value)
                    currentTonePool.Value = tonePool.Value;
            }
            content.Version = model.Version ?? 0;
            _contentService.RequestIndex(content, requestorId: user.Id);
            content = _contentService.UpdateAndSave(content);
        }
        else
        {
            if (content.Versions.ContainsKey(user.Id))
            {
                // Update the version.
                content.Versions[user.Id] = model.Versions[user.Id];
            }
            else
            {
                // Add version.
                content.Versions.Add(user.Id, model.Versions[user.Id]);
            }

            content = _contentService.UpdateAndSave(content);
        }

        // Inform other users of the updated content.
        if (!content.IsPrivate)
            await _kafkaMessenger.SendMessageAsync(_kafkaHubOptions.HubTopic, new KafkaHubMessage(HubEvent.SendAll, new KafkaInvocationMessage(MessageTarget.ContentUpdated, new[] { new ContentMessageModel(content) })));

        return new JsonResult(new ContentModel(content));
    }

    /// <summary>
    /// Delete content for the specified 'id'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ContentModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Content" })]
    public IActionResult Delete([FromBody] ContentModel model)
    {
        var user = _impersonate.GetCurrentUser();
        var content = _contentService.FindById(model.Id) ?? throw new NoContentException("Content does not exist");

        // If user does not own the content and hasn't submitted a version.
        if (content.OwnerId != user.Id && !model.Versions.ContainsKey(user.Id)) throw new NotAuthorizedException("User does not own content");

        if (content.OwnerId == user.Id)
        {
            // Delete custom content owned by user, and remove it from Elasticsearch.
            _contentService.RequestIndex(content.Id, Entities.IndexRequestAction.Delete, user.Id);
            _contentService.DeleteAndSave(content);
        }
        else
        {
            // Remove the version only.
            content.Versions.Remove(user.Id);
            _contentService.UpdateAndSave(content);
        }
        return new JsonResult(model);
    }

    /// <summary>
    /// Send the notification to the specified colleague.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="colleagueId"></param>
    /// <param name="notificationId"></param>
    /// <returns></returns>
    [HttpPost("{contentId}/share")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public async Task<IActionResult> ShareAsync(long contentId, int colleagueId, int notificationId)
    {
        var notification = _notificationService.FindById(notificationId) ?? throw new NoContentException();
        var user = _impersonate.GetCurrentUser();

        var colleague = _userService.FindById(colleagueId) ?? throw new NotAuthorizedException("Colleague does not exist");

        var request = new NotificationRequestModel(NotificationDestination.NotificationService, new { })
        {
            NotificationId = notification.Id,
            ContentId = contentId,
            RequestorId = user.Id,
            To = !String.IsNullOrWhiteSpace(colleague.PreferredEmail) ? colleague.PreferredEmail : colleague.Email,
            IsPreview = true,
            IgnoreValidation = true,
        };
        await _kafkaMessenger.SendMessageAsync(_kafkaOptions.NotificationTopic, request);
        return new JsonResult(new NotificationModel(notification, _serializerOptions));
    }

    /// <summary>
    /// Send the notification to the specified email address.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="email"></param>
    /// <param name="notificationId"></param>
    /// <returns></returns>
    [HttpPost("{contentId}/share/email")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(NotificationModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Notification" })]
    public async Task<IActionResult> ShareEmailAsync(long contentId, string email, int notificationId)
    {
        var notification = _notificationService.FindById(notificationId) ?? throw new NoContentException();
        var user = _impersonate.GetCurrentUser();
        var subscriber = _userService.FindByEmail(email).FirstOrDefault() ?? throw new InvalidOperationException("Subscriber does not exist");

        var request = new NotificationRequestModel(NotificationDestination.NotificationService, new { })
        {
            NotificationId = notification.Id,
            ContentId = contentId,
            RequestorId = user.Id,
            To = !String.IsNullOrWhiteSpace(subscriber.PreferredEmail) ? subscriber.PreferredEmail : subscriber.Email,
            IsPreview = true,
            IgnoreValidation = true,
        };
        await _kafkaMessenger.SendMessageAsync(_kafkaOptions.NotificationTopic, request);
        return new JsonResult(new NotificationModel(notification, _serializerOptions));
    }
    #endregion

    #region Helpers
    /// <summary>
    /// Determine whether the extension of the specified path is one of the file types that can be downloaded anonymously.
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    private bool IsAnonymousDownloadFileType(string? path)
    {
        var ext = Path.GetExtension(path)?.TrimStart('.');
        return _storageOptions.AllowAnonymousDownloadFileTypes.Any(value => String.Equals(value, ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Resolve the specified path under the upload directory.
    /// </summary>
    /// <param name="path"></param>
    /// <returns>The full path, or null when the path does not stay within the upload directory.</returns>
    private string? ResolveUploadPath(string path)
    {
        try
        {
            return StoragePath.Resolve(_storageOptions.GetUploadPath(), path);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
    #endregion
}
