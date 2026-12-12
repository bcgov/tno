using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Helpers;
using TNO.API.Config;
using TNO.API.Models;
using TNO.API.Models.Live;
using TNO.Core.Exceptions;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Entities.Models;
using TNO.Keycloak;
using TNO.Models.Filters;

namespace TNO.API.Areas.Editor.Controllers;

/// <summary>
/// LiveEventController class, provides endpoints for editors to schedule, start and stop live events.
/// </summary>
[ClientRoleAuthorize(ClientRole.Editor)]
[ApiController]
[Area("editor")]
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
    private readonly ILiveSourceService _sourceService;
    private readonly ILiveEventMessenger _messenger;
    private readonly LiveIngestState _ingestState;
    private readonly LiveEventOptions _options;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveEventController object, initializes with specified parameters.
    /// </summary>
    public LiveEventController(
        ILiveEventService service,
        ILiveSourceService sourceService,
        ILiveEventMessenger messenger,
        LiveIngestState ingestState,
        IOptions<LiveEventOptions> options)
    {
        _service = service;
        _sourceService = sourceService;
        _messenger = messenger;
        _ingestState = ingestState;
        _options = options.Value;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// A page of live events that match the filter (name, status, liveSourceId, page, quantity, sort).
    /// Without a sort, live events come first, then the newest.
    /// </summary>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IPaged<LiveEventModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult Find()
    {
        var uri = new Uri(this.Request.GetDisplayUrl());
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        var result = _service.Find(new LiveEventFilter(query));
        var page = new Paged<LiveEventModel>(result.Items.Select(e => new LiveEventModel(e)), result.Page, result.Quantity, result.Total);
        return new JsonResult(page);
    }

    /// <summary>
    /// The live sources events can stream from.
    /// </summary>
    [HttpGet("sources")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveSourceModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindSources()
    {
        return new JsonResult(_sourceService.FindAll().Where(s => s.IsEnabled).Select(s => new LiveSourceModel(s)));
    }

    /// <summary>
    /// The live event with the specified 'id'.
    /// </summary>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult FindById(int id)
    {
        var result = _service.FindById(id) ?? throw new NoContentException();
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// Schedule a live event.
    /// </summary>
    [HttpPost]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.Created)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> AddAsync([FromBody] LiveEventModel model)
    {
        var entity = model.CopyTo(new LiveEvent(model.Name, model.LiveSourceId));
        entity.Status = LiveEventStatus.Scheduled;
        var result = _service.AddAndSave(entity);
        result = _service.FindById(result.Id)!;
        await _messenger.SendEventChangedAsync(result, false, false);
        return CreatedAtAction(nameof(FindById), new { id = result.Id }, new LiveEventModel(result));
    }

    /// <summary>
    /// Update the live event's details. Use start/stop/cancel to change its status.
    /// </summary>
    [HttpPut("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> UpdateAsync(int id, [FromBody] LiveEventModel model)
    {
        var entity = _service.FindById(id) ?? throw new NoContentException();
        if (entity.Status == LiveEventStatus.Live && entity.LiveSourceId != model.LiveSourceId)
            throw new InvalidOperationException("The live source cannot change while the event is live");
        model.CopyTo(entity);
        var result = _service.UpdateAndSave(entity);
        result = _service.FindById(result.Id)!;
        await _messenger.SendEventChangedAsync(result, false, false);
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// Start the live event: from now on the source's audio is stored, transcribed and matched against keywords.
    /// </summary>
    [HttpPut("{id}/start")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> StartAsync(int id)
    {
        var result = _service.Start(id, _options.ReplayDays);
        _ingestState.ClearEvent(result.LiveSourceId);
        await _messenger.SendEventChangedAsync(result, true, false);
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// Stop the live event. The recording is then saved as content.
    /// </summary>
    [HttpPut("{id}/stop")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> StopAsync(int id)
    {
        var current = _service.FindById(id) ?? throw new NoContentException();
        var wasLive = current.Status == LiveEventStatus.Live;
        var result = _service.Stop(id, "Stopped by editor");
        _ingestState.ClearEvent(result.LiveSourceId);
        await _messenger.SendEventChangedAsync(result, false, wasLive);
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// Cancel a scheduled live event.
    /// </summary>
    [HttpPut("{id}/cancel")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public async Task<IActionResult> CancelAsync(int id)
    {
        var entity = _service.FindById(id) ?? throw new NoContentException();
        if (entity.Status != LiveEventStatus.Scheduled) throw new InvalidOperationException("Only a scheduled event can be cancelled");
        entity.Status = LiveEventStatus.Cancelled;
        var result = _service.UpdateAndSave(entity);
        result = _service.FindById(result.Id)!;
        await _messenger.SendEventChangedAsync(result, false, false);
        return new JsonResult(new LiveEventModel(result));
    }

    /// <summary>
    /// Delete a live event that is not live.
    /// </summary>
    [HttpDelete("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveEventModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveEvent" })]
    public IActionResult Delete(int id)
    {
        var entity = _service.FindById(id) ?? throw new NoContentException();
        if (entity.Status == LiveEventStatus.Live) throw new InvalidOperationException("Stop the event before deleting it");
        _service.DeleteAndSave(entity);
        return new JsonResult(new LiveEventModel(entity));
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
    #endregion
}
