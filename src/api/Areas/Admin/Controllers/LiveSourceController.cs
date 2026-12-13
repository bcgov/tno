using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Models;
using TNO.API.Models.Live;
using TNO.Core.Exceptions;
using TNO.Core.Live;
using TNO.DAL.Services;
using TNO.Keycloak;

namespace TNO.API.Areas.Admin.Controllers;

/// <summary>
/// LiveSourceController class, provides endpoints to manage the capture devices that stream live audio.
/// </summary>
[ClientRoleAuthorize(ClientRole.Administrator)]
[ApiController]
[Area("admin")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/live-sources")]
[Route("api/[area]/live-sources")]
[Route("v{version:apiVersion}/[area]/live-sources")]
[Route("[area]/live-sources")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public class LiveSourceController : ControllerBase
{
    #region Variables
    private readonly ILiveSourceService _service;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveSourceController object, initializes with specified parameters.
    /// </summary>
    /// <param name="service"></param>
    public LiveSourceController(ILiveSourceService service)
    {
        _service = service;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// All live sources.
    /// </summary>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveSourceModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveSource" })]
    public IActionResult FindAll()
    {
        return new JsonResult(_service.FindAll().Select(s => new LiveSourceModel(s)));
    }

    /// <summary>
    /// The live source with the specified 'id'.
    /// </summary>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveSourceModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveSource" })]
    public IActionResult FindById(int id)
    {
        var result = _service.FindById(id) ?? throw new NoContentException();
        return new JsonResult(new LiveSourceModel(result));
    }

    /// <summary>
    /// Add a live source. The response contains its ingest key, which is not returned again.
    /// </summary>
    [HttpPost]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveSourceKeyModel), (int)HttpStatusCode.Created)]
    [SwaggerOperation(Tags = new[] { "LiveSource" })]
    public IActionResult Add([FromBody] LiveSourceModel model)
    {
        var key = LiveIngestKey.Generate();
        var entity = new Entities.LiveSource(model.Name, LiveIngestKey.Hash(key))
        {
            Description = model.Description,
            IsEnabled = model.IsEnabled,
            SortOrder = model.SortOrder,
            Language = String.IsNullOrWhiteSpace(model.Language) ? "en-CA" : model.Language,
        };
        var result = _service.AddAndSave(entity);
        return CreatedAtAction(nameof(FindById), new { id = result.Id }, new LiveSourceKeyModel(new LiveSourceModel(result), key));
    }

    /// <summary>
    /// Update the live source. Its ingest key does not change.
    /// </summary>
    [HttpPut("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveSourceModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveSource" })]
    public IActionResult Update(int id, [FromBody] LiveSourceModel model)
    {
        var entity = _service.FindById(id) ?? throw new NoContentException();
        entity.Name = model.Name;
        entity.Description = model.Description;
        entity.IsEnabled = model.IsEnabled;
        entity.SortOrder = model.SortOrder;
        entity.Language = String.IsNullOrWhiteSpace(model.Language) ? "en-CA" : model.Language;
        entity.Version = model.Version ?? 0;
        var result = _service.UpdateAndSave(entity);
        return new JsonResult(new LiveSourceModel(result));
    }

    /// <summary>
    /// Replace the live source's ingest key. The old key stops working immediately; the response contains the new one.
    /// </summary>
    [HttpPost("{id}/key")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveSourceKeyModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveSource" })]
    public IActionResult RotateKey(int id)
    {
        var entity = _service.FindById(id) ?? throw new NoContentException();
        var key = LiveIngestKey.Generate();
        entity.IngestKeyHash = LiveIngestKey.Hash(key);
        var result = _service.UpdateAndSave(entity);
        return new JsonResult(new LiveSourceKeyModel(new LiveSourceModel(result), key));
    }

    /// <summary>
    /// Delete the live source. A source with events cannot be deleted; disable it instead.
    /// </summary>
    [HttpDelete("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveSourceModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveSource" })]
    public IActionResult Delete(int id)
    {
        var entity = _service.FindById(id) ?? throw new NoContentException();
        _service.DeleteAndSave(entity);
        return new JsonResult(new LiveSourceModel(entity));
    }
    #endregion
}
