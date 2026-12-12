using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Models;
using TNO.API.Models.Live;
using TNO.DAL.Services;
using TNO.Keycloak;

namespace TNO.API.Areas.Services.Controllers;

/// <summary>
/// LiveKeywordAlertController class, provides endpoints for the notification service to send live keyword alerts.
/// </summary>
[ClientRoleAuthorize(ClientRole.Administrator)]
[ApiController]
[Area("services")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/live-keyword-alerts")]
[Route("api/[area]/live-keyword-alerts")]
[Route("v{version:apiVersion}/[area]/live-keyword-alerts")]
[Route("[area]/live-keyword-alerts")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public class LiveKeywordAlertController : ControllerBase
{
    #region Variables
    private readonly ILiveKeywordAlertService _service;
    private readonly ILiveKeywordGroupService _groupService;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveKeywordAlertController object, initializes with specified parameters.
    /// </summary>
    /// <param name="service"></param>
    /// <param name="groupService"></param>
    public LiveKeywordAlertController(ILiveKeywordAlertService service, ILiveKeywordGroupService groupService)
    {
        _service = service;
        _groupService = groupService;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// The alert with the specified 'id', with its group and event.
    /// </summary>
    [HttpGet("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordAlertModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordAlert" })]
    public IActionResult FindById(long id)
    {
        var result = _service.FindWithDetails(id);
        if (result == null) return NoContent();
        return new JsonResult(new LiveKeywordAlertModel(result));
    }

    /// <summary>
    /// Whether the notification belongs to a live keyword group (and so must not be run as a content notification).
    /// </summary>
    [HttpGet("notifications/{notificationId}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(bool), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordAlert" })]
    public IActionResult IsLiveKeywordNotification(int notificationId)
    {
        return new JsonResult(_groupService.IsLiveKeywordNotification(notificationId));
    }
    #endregion
}
