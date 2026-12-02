using TNO.API.Filters;
using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Helpers;
using TNO.API.Helpers;
using TNO.API.Models;
using TNO.API.Models.Live;
using TNO.Core.Exceptions;
using TNO.Core.Storage.Live;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Keycloak;

namespace TNO.API.Areas.Subscriber.Controllers;

/// <summary>
/// LiveEventController class, provides endpoints for subscribers to follow live events.
/// </summary>
[ClientRoleAuthorize(ClientRole.Subscriber)]
[SubscriberFeature("liveEvents")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ApiController]
[Area("subscriber")]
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
    private readonly ILiveKeywordAlertService _alertService;
    private readonly ILiveMediaStore _store;
    private readonly IImpersonationHelper _impersonate;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveEventController object, initializes with specified parameters.
    /// </summary>
    /// <param name="service"></param>
    /// <param name="alertService"></param>
    /// <param name="store"></param>
    /// <param name="impersonate"></param>
    public LiveEventController(ILiveEventService service, ILiveKeywordAlertService alertService, ILiveMediaStore store, IImpersonationHelper impersonate)
    {
        _service = service;
        _alertService = alertService;
        _store = store;
        _impersonate = impersonate;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// The live, upcoming and recently ended (replayable) events.
    /// </summary>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveEventModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindAll()
    {
        return new JsonResult(_service.FindForSubscriber(DateTime.UtcNow).Select(e => new LiveEventModel(e)));
    }

    /// <summary>
    /// The event with the specified 'id'.
    /// </summary>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindById(int id)
    {
        var result = FindVisible(id);
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// The event's transcript lines after 'afterSequence'.
    /// </summary>
    [HttpGet("{id}/transcripts")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveTranscriptModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindTranscripts(int id, [FromQuery] int? afterSequence = null, [FromQuery] int? limit = null)
    {
        FindVisible(id);
        return new JsonResult(_service.FindTranscripts(id, afterSequence, limit).Select(t => new LiveTranscriptModel(t)));
    }

    /// <summary>
    /// The alerts raised during the event for keyword groups the current user owns or is subscribed to.
    /// </summary>
    [HttpGet("{id}/alerts")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveKeywordAlertModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindAlerts(int id)
    {
        FindVisible(id);
        var user = _impersonate.GetCurrentUser();
        return new JsonResult(_alertService.FindForEvent(id, user.Id).Select(a => new LiveKeywordAlertModel(a)));
    }

    /// <summary>
    /// The event's HLS playlist: 'live' while it is live, 'replay' once it has ended.
    /// </summary>
    [HttpGet("{id}/stream/{name}.m3u8")]
    [Produces("application/vnd.apple.mpegurl")]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> GetPlaylistAsync(int id, string name)
    {
        // The key is built from the id and a fixed name, never from the route value.
        var key = name switch
        {
            "live" => LiveMediaKey.LivePlaylist(id),
            "replay" => LiveMediaKey.ReplayPlaylist(id),
            _ => null,
        };
        if (key == null) return NotFound();
        FindVisible(id);
        var stream = await _store.GetAsync(key);
        if (stream == null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        return File(stream, "application/vnd.apple.mpegurl");
    }

    /// <summary>
    /// An audio segment of the event.
    /// </summary>
    [HttpGet("{id}/stream/{sequence:long}.ts")]
    [Produces("video/mp2t")]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> GetSegmentAsync(int id, long sequence)
    {
        FindVisible(id);
        var stream = await _store.GetAsync(LiveMediaKey.Segment(id, sequence));
        if (stream == null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=3600";
        return File(stream, "video/mp2t");
    }
    #endregion

    #region Methods
    private LiveEvent FindVisible(int id)
    {
        var result = _service.FindById(id) ?? throw new NoContentException("Live event does not exist");
        if (!result.IsEnabled || result.Status == LiveEventStatus.Cancelled) throw new NoContentException("Live event does not exist");
        return result;
    }
    #endregion
}
