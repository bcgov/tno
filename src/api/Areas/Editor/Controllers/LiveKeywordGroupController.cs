using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Models;
using TNO.API.Models.Live;
using TNO.Core.Exceptions;
using TNO.DAL.Services;
using TNO.Keycloak;

namespace TNO.API.Areas.Editor.Controllers;

/// <summary>
/// LiveKeywordGroupController class, provides endpoints for editors to see and manage every
/// subscriber's live keyword groups and who is subscribed to them.
/// </summary>
[ClientRoleAuthorize(ClientRole.Editor)]
[ApiController]
[Area("editor")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/live-keyword-groups")]
[Route("api/[area]/live-keyword-groups")]
[Route("v{version:apiVersion}/[area]/live-keyword-groups")]
[Route("[area]/live-keyword-groups")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public class LiveKeywordGroupController : ControllerBase
{
    #region Variables
    private readonly ILiveKeywordGroupService _service;
    private readonly IUserService _userService;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveKeywordGroupController object, initializes with specified parameters.
    /// </summary>
    /// <param name="service"></param>
    /// <param name="userService"></param>
    public LiveKeywordGroupController(ILiveKeywordGroupService service, IUserService userService)
    {
        _service = service;
        _userService = userService;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// Every keyword group with its owner and subscribers.
    /// </summary>
    /// <returns></returns>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveKeywordGroupModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult FindAll()
    {
        return new JsonResult(_service.FindAllWithSubscribers().Select(g => new LiveKeywordGroupModel(g)));
    }

    /// <summary>
    /// Up to 20 users whose name, username or email contains the keyword, for the subscriber picker.
    /// </summary>
    /// <param name="keyword"></param>
    /// <returns></returns>
    [HttpGet("users")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveKeywordSubscriberModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult SearchUsers([FromQuery] string? keyword = null)
    {
        return new JsonResult(_service.SearchUsers(keyword, 20).Select(u => new LiveKeywordSubscriberModel(u)));
    }

    /// <summary>
    /// Update a keyword group's name, keywords and whether it is on. The owner does not change.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordGroupModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult Update(int id, [FromBody] LiveKeywordGroupModel model)
    {
        if (String.IsNullOrWhiteSpace(model.Name)) throw new BadRequestException("Name is required");
        var result = _service.UpdateGroup(id, model.Name.Trim(), model.Description, model.Keywords, model.IsEnabled, model.Version ?? 0, null, model.Color);
        return new JsonResult(new LiveKeywordGroupModel(result));
    }

    /// <summary>
    /// Delete a keyword group and its notification.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    [HttpDelete("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordGroupModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult Delete(int id)
    {
        var group = _service.FindWithSubscribers(id) ?? throw new NoContentException("Live keyword group does not exist");
        _service.DeleteGroup(id);
        return new JsonResult(new LiveKeywordGroupModel(group));
    }

    /// <summary>
    /// Subscribe or unsubscribe users (by user id or email). Unsubscribing never deletes the row.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="subscribers"></param>
    /// <returns></returns>
    [HttpPut("{id}/subscribers")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordGroupModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult UpdateSubscribers(int id, [FromBody] IEnumerable<LiveKeywordSubscriberModel> subscribers)
    {
        _ = _service.FindWithSubscribers(id) ?? throw new NoContentException("Live keyword group does not exist");
        var changes = new List<(int UserId, bool IsSubscribed)>();
        foreach (var subscriber in subscribers)
        {
            var userId = subscriber.UserId;
            if (userId == 0)
            {
                if (String.IsNullOrWhiteSpace(subscriber.Email)) throw new BadRequestException("A subscriber needs a user id or an email");
                var users = _userService.FindByEmail(subscriber.Email.Trim()).ToArray();
                if (users.Length == 0) throw new BadRequestException($"No user has the email '{subscriber.Email}'");
                userId = users.First().Id;
            }
            changes.Add((userId, subscriber.IsSubscribed));
        }
        return new JsonResult(new LiveKeywordGroupModel(_service.UpdateSubscribers(id, changes)));
    }
    #endregion
}
