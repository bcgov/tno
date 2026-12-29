using System.Net;
using System.Net.Mime;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Subscriber.Models.ReportInstance;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.API.Models;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.DAL.Services;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Keycloak;
using TNO.Reports;
using TNO.TemplateEngine.Models.Reports;

namespace TNO.API.Areas.Subscriber.Controllers;

/// <summary>
/// ReportController class, provides Report endpoints for the api.
/// </summary>
[ClientRoleAuthorize(ClientRole.Subscriber)]
[ApiController]
[Area("subscriber")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/report/instances")]
[Route("api/[area]/report/instances")]
[Route("v{version:apiVersion}/[area]/report/instances")]
[Route("[area]/report/instances")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public class ReportInstanceController : ControllerBase
{
    #region Variables
    /// <summary>
    /// The request header that carries the link grant of an emailed report link.
    /// </summary>
    public const string LinkGrantHeader = "X-Link-Grant";

    private readonly IReportService _reportService;
    private readonly IReportInstanceService _reportInstanceService;
    private readonly IUserService _userService;
    private readonly IReportHelper _reportHelper;
    private readonly IImpersonationHelper _impersonate;
    private readonly IKafkaMessenger _kafkaProducer;
    private readonly KafkaOptions _kafkaOptions;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly Helpers.WatchSubscriptionChange _watch;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a ReportInstanceController object, initializes with specified parameters.
    /// </summary>
    /// <param name="reportService"></param>
    /// <param name="reportInstanceService"></param>
    /// <param name="userService"></param>
    /// <param name="impersonateHelper"></param>
    /// <param name="reportHelper"></param>
    /// <param name="kafkaProducer"></param>
    /// <param name="kafkaOptions"></param>
    /// <param name="watch"></param>
    /// <param name="serializerOptions"></param>
    public ReportInstanceController(
        IReportService reportService,
        IReportInstanceService reportInstanceService,
        IUserService userService,
        IImpersonationHelper impersonateHelper,
        IReportHelper reportHelper,
        IKafkaMessenger kafkaProducer,
        IOptions<KafkaOptions> kafkaOptions,
        Helpers.WatchSubscriptionChange watch,
        IOptions<JsonSerializerOptions> serializerOptions)
    {
        _reportService = reportService;
        _reportInstanceService = reportInstanceService;
        _userService = userService;
        _impersonate = impersonateHelper;
        _reportHelper = reportHelper;
        _kafkaProducer = kafkaProducer;
        _kafkaOptions = kafkaOptions.Value;
        _watch = watch;
        _serializerOptions = serializerOptions.Value;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// Get the chart data stored for the report instance.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="NoContentException"></exception>
    /// <exception cref="NotAuthorizedException"></exception>
    [HttpGet("{id}/charts")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<API.Areas.Subscriber.Models.Report.ReportInstanceChartModel>), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "ReportInstance" })]
    public IActionResult GetCharts(long id)
    {
        var user = _impersonate.GetCurrentUser();
        var instance = _reportInstanceService.FindById(id) ?? throw new NoContentException("Report instance does not exist");
        if (instance.OwnerId != user.Id && instance.Report?.OwnerId != user.Id && instance.Report?.IsPublic != true)
            throw new NotAuthorizedException("Not authorized to view this report instance");
        return new JsonResult(_reportInstanceService.FindCharts(id).Select(c => new API.Areas.Subscriber.Models.Report.ReportInstanceChartModel(c)));
    }

    /// <summary>
    /// Find report instance for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="includeContent"></param>
    /// <param name="publishedOn"></param>
    /// <returns></returns>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ReportInstanceModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "ReportInstance" })]
    public IActionResult FindById(long id, bool includeContent = false, [FromQuery] DateTime? publishedOn = null)
    {
        var user = _impersonate.GetCurrentUser();
        var instance = publishedOn == null ? _reportInstanceService.FindById(id) : _reportInstanceService.FindInstanceForReportIdAndDate(id, (DateTime)publishedOn);
        if (instance == null) return new JsonResult(null);
        var report = instance.Report ?? throw new NoContentException("Report does not exist");
        if (instance.OwnerId != user.Id && // User does not own the report instance
            !report.SubscribersManyToMany.Any(s => s.IsSubscribed && s.UserId == user.Id) &&  // User is not subscribed to the report
            !report.IsPublic) throw new NotAuthorizedException("Not authorized to use this report"); // Report is not public

        var model = new ReportInstanceModel(instance);
        if (includeContent)
            model.Content = _reportInstanceService.GetContentForInstance(id).Select(c => new ReportInstanceContentModel(c));
        return new JsonResult(model);
    }

    /// <summary>
    /// Add report instance for the specified 'id'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ReportInstanceModel), (int)HttpStatusCode.Created)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "ReportInstance" })]
    public IActionResult Add([FromBody] ReportInstanceModel model)
    {
        var user = _impersonate.GetCurrentUser();
        var report = _reportService.FindById(model.ReportId) ?? throw new NoContentException("Report does not exist");
        if (report.OwnerId != user.Id && // User does not own the report instance
            !report.SubscribersManyToMany.Any(s => s.IsSubscribed && s.UserId == user.Id) &&  // User is not subscribed to the report
            !report.IsPublic) throw new NotAuthorizedException("Not authorized to use this report"); // Report is not public
        var result = _reportInstanceService.AddAndSave((Entities.ReportInstance)model);
        return CreatedAtAction(nameof(FindById), new { id = result.Id }, new ReportInstanceModel(result));
    }

    /// <summary>
    /// Update report instance for the specified 'id'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ReportInstanceModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "ReportInstance" })]
    public async Task<IActionResult> UpdateAsync([FromBody] ReportInstanceModel model)
    {
        var reportInstance = (Entities.ReportInstance)model;
        var user = _impersonate.GetCurrentUser();
        // TODO: The report should not be updated by this process.
        if (reportInstance.Report != null)
            await _watch.AlertReportSubscriptionChangedAsync(reportInstance.Report, this.User, "API Subscriber Report Instance Controller Update endpoint.");
        var instance = _reportInstanceService.FindByKey(model.Id) ?? throw new NoContentException("Report does not exist");
        if (instance.OwnerId != user.Id) throw new NotAuthorizedException("Not authorized to update this report"); // Report is not public
        _reportInstanceService.ClearChangeTracker();
        _reportInstanceService.UpdateAndSave(reportInstance, true);
        return FindById(model.Id);
    }

    /// <summary>
    /// Delete report instance for the specified 'id'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ReportInstanceModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "ReportInstance" })]
    public IActionResult Delete([FromBody] ReportInstanceModel model)
    {
        var user = _impersonate.GetCurrentUser();
        var instance = _reportInstanceService.FindByKey(model.Id) ?? throw new NoContentException("Report does not exist");
        if (instance.OwnerId != user.Id) throw new NotAuthorizedException("Not authorized to delete this report"); // Report is not public
        _reportInstanceService.DeleteAndSave(instance);
        return new JsonResult(model);
    }

    /// <summary>
    /// Return the specified report instance for viewing.
    /// A request that carries a current link grant for the instance in the 'X-Link-Grant' header is given the stored report without signing in.
    /// A grant never generates a report: every other request is answered by the signed-in viewer's own rights, which belong to
    /// the owner of the instance, a subscriber of the report, anyone when the report is public, and an administrator.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="linkGrantService"></param>
    /// <param name="regenerate"></param>
    /// <returns></returns>
    /// <exception cref="NotAuthorizedException"></exception>
    [HttpPost("{id}/view")]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ReportResultModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    [SwaggerOperation(Tags = new[] { "Report" })]
    public async Task<IActionResult> ViewAsync(int id, [FromServices] ILinkGrantService linkGrantService, bool regenerate = false)
    {
        // A grant only ever shows what is stored, so it is not looked up for a request to regenerate.
        var hasGrant = !regenerate && HasLinkGrant(linkGrantService, id);
        var isSignedIn = this.User.Identity?.IsAuthenticated == true;
        if (!hasGrant && !isSignedIn) return Unauthorized();

        // A report instance that no longer exists (e.g. purged by history retention) is not found.
        var instance = _reportInstanceService.FindById(id);

        // A collection-only report's headline list is always built from its current stories.
        var generate = regenerate || instance == null || String.IsNullOrWhiteSpace(instance.Body) || instance.Report.IsCollectionOnly();
        if (hasGrant && instance != null && !generate)
        {
            // The response was authorized by the link, so it is not kept by a browser or a proxy.
            this.Response.Headers.CacheControl = "no-store";
            _reportInstanceService.ValidateReportSize(instance, true);
            return new JsonResult(new ReportResultModel(instance));
        }

        if (!isSignedIn) return Unauthorized();
        var user = _impersonate.GetCurrentUser();
        if (instance == null) return NoContent();
        var report = instance.Report;
        if (report == null) return NotFound();
        if (instance.OwnerId != user.Id && // User does not own the report instance
            !report.SubscribersManyToMany.Any(s => s.IsSubscribed && s.UserId == user.Id) &&  // User is not subscribed to the report
            !report.IsPublic && // Report is not public
            !IsAdministrator(user)) throw new NotAuthorizedException("Not authorized to view this report");

        if (generate)
        {
            _reportInstanceService.ValidateReportSize(instance);
            instance.ContentManyToMany.AddRange(_reportInstanceService.GetContentForInstance(id));
            // AI sections are not waited for; the user is notified when they are ready.
            var result = await _reportHelper.PreviewReportInstanceAsync(new Services.Models.ReportInstance.ReportInstanceModel(instance, _serializerOptions), user.Id);
            return new JsonResult(result);
        }

        _reportInstanceService.ValidateReportSize(instance, true);
        return new JsonResult(new ReportResultModel(instance));
    }

    /// <summary>
    /// Describe the requests the AI section sends for this instance's content with its saved
    /// settings, without sending any. Anyone who may view the instance may see them.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="sectionId"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    [HttpGet("{id}/ai-sections/{sectionId}/prompt")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(TNO.API.Areas.Services.Models.ReportAIResult.ReportAISectionPromptModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Report" })]
    public async Task<IActionResult> DescribeAISectionAsync(long id, int sectionId, CancellationToken cancellationToken)
    {
        var instance = _reportInstanceService.FindById(id);
        if (instance == null) return NoContent();
        var user = _impersonate.GetCurrentUser();
        var report = instance.Report ?? throw new NoContentException("Report does not exist");
        if (instance.OwnerId != user.Id &&
            !report.SubscribersManyToMany.Any(s => s.IsSubscribed && s.UserId == user.Id) &&
            !report.IsPublic) throw new NotAuthorizedException("Not authorized to preview this report");
        instance.ContentManyToMany.AddRange(_reportInstanceService.GetContentForInstance(id));
        var model = new Services.Models.ReportInstance.ReportInstanceModel(instance, _serializerOptions);
        var result = await _reportHelper.DescribeReportAISectionAsync(model, sectionId, null, cancellationToken);
        return new JsonResult(result);
    }

    /// <summary>
    /// Send the report to the specified email address.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="to"></param>
    /// <returns></returns>
    [HttpPost("{id}/send")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ReportInstanceModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Report" })]
    public async Task<IActionResult> SendToAsync(int id, string to)
    {
        var user = _impersonate.GetCurrentUser();
        var instance = _reportInstanceService.FindById(id) ?? throw new NoContentException("Report does not exist");
        if (instance.OwnerId != user.Id) throw new NotAuthorizedException("Not authorized to send this report"); // User does not own the report
        instance.Report.ThrowIfCollectionOnly();
        _reportInstanceService.ValidateReportSize(instance);

        var request = new ReportRequestModel(ReportDestination.ReportingService, Entities.ReportType.Content, instance.ReportId, instance.Id, JsonDocument.Parse("{}"))
        {
            RequestorId = user.Id,
            To = to,
            SendToSubscribers = false,
            GenerateInstance = false,
        };
        await _kafkaProducer.SendMessageAsync(_kafkaOptions.ReportingTopic, $"report-{instance.ReportId}", request);
        return new JsonResult(new ReportInstanceModel(instance));
    }

    /// <summary>
    /// Publish the report and send to all subscribers.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="resend"></param>
    /// <returns></returns>
    [HttpPost("{id}/publish")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ReportInstanceModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "Report" })]
    public async Task<IActionResult> PublishAsync(int id, bool resend)
    {
        var user = _impersonate.GetCurrentUser();
        var instance = _reportInstanceService.FindById(id) ?? throw new NoContentException("Report does not exist");
        if (instance.OwnerId != user.Id) throw new NotAuthorizedException("Not authorized to publish this report"); // User does not own the report
        instance.Report.ThrowIfCollectionOnly();
        _reportInstanceService.ValidateReportSize(instance, resend && !String.IsNullOrWhiteSpace(instance.Subject));

        instance.Status = new[] { Entities.ReportStatus.Pending, Entities.ReportStatus.Reopen }.Contains(instance.Status) ? Entities.ReportStatus.Submitted : instance.Status;
        instance = _reportInstanceService.UpdateAndSave(instance);

        var request = new ReportRequestModel(ReportDestination.ReportingService, Entities.ReportType.Content, instance.ReportId, instance.Id, JsonDocument.Parse("{}"))
        {
            RequestorId = user.Id,
            Resend = resend || instance.Status == Entities.ReportStatus.Reopen,
        };
        await _kafkaProducer.SendMessageAsync(_kafkaOptions.ReportingTopic, $"report-{instance.ReportId}", request);
        return new JsonResult(new ReportInstanceModel(instance));
    }

    /// <summary>
    /// Generate an Excel document report.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="groupBy">Date format to group content on.</param>
    /// <returns></returns>
    [HttpGet("{id}/export")]
    [Produces("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "Report" })]
    public FileResult GenerateExcel(int id, string? groupBy)
    {
        var user = _impersonate.GetCurrentUser();
        var instance = _reportInstanceService.FindById(id) ?? throw new NoContentException("Report does not exist");
        if (instance.OwnerId != user.Id) throw new NotAuthorizedException("User does not have permission to export this report");
        var content = _reportInstanceService.GetContentForInstance(id);
        instance.ContentManyToMany.AddRange(content);

        var helper = new ReportXlsExport("Report", _serializerOptions);
        var report = helper.GenerateExcel(instance, groupBy);

        using var stream = new MemoryStream();
        report.Write(stream);
        var bytes = stream.ToArray();

        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }
    #endregion

    #region Methods
    /// <summary>
    /// Determine whether the request carries a current link grant for the specified report instance.
    /// The grant is read from its header only, and its value is not written to any log.
    /// </summary>
    /// <param name="linkGrantService"></param>
    /// <param name="instanceId"></param>
    /// <returns></returns>
    private bool HasLinkGrant(ILinkGrantService linkGrantService, long instanceId)
    {
        var values = this.Request.Headers[LinkGrantHeader];
        return values.Count == 1 && linkGrantService.IsValid(values[0], instanceId);
    }

    private static bool IsAdministrator(Entities.User user)
    {
        return user.Roles.Split(',').Contains($"[{ClientRole.Administrator.GetName()}]");
    }
    #endregion
}
