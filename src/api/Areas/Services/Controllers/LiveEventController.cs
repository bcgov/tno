using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Helpers;
using TNO.API.Config;
using TNO.API.Models;
using TNO.API.Models.Live;
using TNO.Core.Exceptions;
using TNO.DAL.Services;
using TNO.Keycloak;

namespace TNO.API.Areas.Services.Controllers;

/// <summary>
/// LiveEventController class, provides endpoints for the live-transcription service.
/// </summary>
[ClientRoleAuthorize(ClientRole.Administrator)]
[ApiController]
[Area("services")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/live-events")]
[Route("api/[area]/live-events")]
[Route("v{version:apiVersion}/[area]/live-events")]
[Route("[area]/live-events")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public class LiveEventController : ControllerBase
{
    #region Variables
    private readonly ILiveEventService _service;
    private readonly ILiveEventMessenger _messenger;
    private readonly LiveIngestState _ingestState;
    private readonly LiveEventOptions _options;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveEventController object, initializes with specified parameters.
    /// </summary>
    /// <param name="service"></param>
    /// <param name="messenger"></param>
    /// <param name="ingestState"></param>
    /// <param name="options"></param>
    public LiveEventController(ILiveEventService service, ILiveEventMessenger messenger, LiveIngestState ingestState, IOptions<LiveEventOptions> options)
    {
        _service = service;
        _messenger = messenger;
        _ingestState = ingestState;
        _options = options.Value;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// The live events with the specified statuses (all when none are specified).
    /// </summary>
    /// <param name="status"></param>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveEventModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindAll([FromQuery] Entities.LiveEventStatus[]? status = null)
    {
        return new JsonResult(_service.FindAll(status).Select(e => new LiveEventModel(e)));
    }

    /// <summary>
    /// The live event with the specified 'id'.
    /// </summary>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindById(int id)
    {
        var result = _service.FindById(id);
        if (result == null) return NoContent();
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// The event's transcript.
    /// </summary>
    [HttpGet("{id}/transcripts")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveTranscriptModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindTranscripts(int id, [FromQuery] int? afterSequence = null)
    {
        return new JsonResult(_service.FindTranscripts(id, afterSequence).Select(t => new LiveTranscriptModel(t)));
    }

    /// <summary>
    /// Add a final transcript line: store it, send it to browsers, match it against keyword groups and request a notification for each new match.
    /// </summary>
    [HttpPost("{id}/transcripts")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveTranscriptModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> AddTranscriptAsync(int id, [FromBody] LiveTranscriptModel model)
    {
        if (String.IsNullOrWhiteSpace(model.Text)) throw new BadRequestException("Transcript text is required");
        model.LiveEventId = id;
        var (transcript, alerts) = _service.AddTranscript(model.ToEntity(), _options.ExcerptLines);
        var result = new LiveTranscriptModel(transcript);
        await _messenger.SendTranscriptAsync(result);
        foreach (var alert in alerts)
            await _messenger.SendAlertAsync(alert);
        return new JsonResult(result);
    }

    /// <summary>
    /// Send the partial text of the line being recognized to browsers. It is not stored.
    /// </summary>
    [HttpPost("{id}/interim")]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> SendInterimAsync(int id, [FromBody] LiveTranscriptModel model)
    {
        model.LiveEventId = id;
        await _messenger.SendInterimAsync(model);
        return NoContent();
    }

    /// <summary>
    /// End the live event (e.g. the service detected silence or the maximum duration).
    /// </summary>
    [HttpPut("{id}/stop")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> StopAsync(int id, [FromQuery] string reason = "Stopped by service")
    {
        var current = _service.FindById(id) ?? throw new NoContentException();
        var wasLive = current.Status == Entities.LiveEventStatus.Live;
        var result = _service.Stop(id, reason);
        _ingestState.ClearEvent(result.LiveSourceId);
        await _messenger.SendEventChangedAsync(result, false, wasLive);
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// Record the content created from the event's recording.
    /// </summary>
    [HttpPut("{id}/content/{contentId}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> UpdateContentAsync(int id, long contentId)
    {
        var result = _service.UpdateContent(id, contentId);
        await _messenger.SendEventChangedAsync(result, false, false);
        return new JsonResult(new LiveEventModel(result));
    }
    #endregion
}
