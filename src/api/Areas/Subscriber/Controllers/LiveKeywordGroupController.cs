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
using TNO.Core.Extensions;
using TNO.DAL.Services;
using TNO.Keycloak;

namespace TNO.API.Areas.Subscriber.Controllers;

/// <summary>
/// LiveKeywordGroupController class, provides endpoints for subscribers to manage their live keyword groups and who receives their alerts.
/// </summary>
[ClientRoleAuthorize(ClientRole.Subscriber)]
[SubscriberFeature("liveEvents")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ApiController]
[Area("subscriber")]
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
    private readonly IImpersonationHelper _impersonate;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveKeywordGroupController object, initializes with specified parameters.
    /// </summary>
    /// <param name="service"></param>
    /// <param name="userService"></param>
    /// <param name="impersonate"></param>
    public LiveKeywordGroupController(ILiveKeywordGroupService service, IUserService userService, IImpersonationHelper impersonate)
    {
        _service = service;
        _userService = userService;
        _impersonate = impersonate;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// The groups the current user owns or is subscribed to.
    /// </summary>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveKeywordGroupModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult FindMine()
    {
        var user = _impersonate.GetCurrentUser();
        return new JsonResult(_service.FindForUser(user.Id).Select(g => new LiveKeywordGroupModel(g)));
    }

    /// <summary>
    /// Add a group owned by the current user, who is subscribed to it.
    /// </summary>
    [HttpPost]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordGroupModel), (int)HttpStatusCode.Created)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult Add([FromBody] LiveKeywordGroupModel model)
    {
        var user = _impersonate.GetCurrentUser();
        if (String.IsNullOrWhiteSpace(model.Name)) throw new BadRequestException("Name is required");
        var result = _service.AddGroup(model.Name.Trim(), model.Description, model.Keywords, model.IsEnabled, user.Id, model.Color);
        return CreatedAtAction(nameof(FindMine), null, new LiveKeywordGroupModel(result));
    }

    /// <summary>
    /// Update a group the current user owns.
    /// </summary>
    [HttpPut("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordGroupModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult Update(int id, [FromBody] LiveKeywordGroupModel model)
    {
        FindOwned(id);
        if (String.IsNullOrWhiteSpace(model.Name)) throw new BadRequestException("Name is required");
        var result = _service.UpdateGroup(id, model.Name.Trim(), model.Description, model.Keywords, model.IsEnabled, model.Version ?? 0, null, model.Color);
        return new JsonResult(new LiveKeywordGroupModel(result));
    }

    /// <summary>
    /// Delete a group the current user owns, and its notification.
    /// </summary>
    [HttpDelete("{id}")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordGroupModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult Delete(int id)
    {
        var group = FindOwned(id);
        _service.DeleteGroup(id);
        return new JsonResult(new LiveKeywordGroupModel(group));
    }

    /// <summary>
    /// Up to 20 users whose name, username or email contains the keyword, for the subscriber picker:
    /// the user's colleagues who are enabled subscribers, or every user for an administrator.
    /// </summary>
    /// <param name="keyword"></param>
    /// <returns></returns>
    [HttpGet("users")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(IEnumerable<LiveKeywordSubscriberModel>), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult SearchUsers([FromQuery] string? keyword = null)
    {
        var user = _impersonate.GetCurrentUser();
        var users = _service.SearchUsers(keyword, 20, IsAdministrator(user) ? null : user.Id);
        return new JsonResult(users.Select(u => new LiveKeywordSubscriberModel(u)));
    }

    /// <summary>
    /// Subscribe users (by id or email) to a group the current user owns, or unsubscribe them.
    /// Without the administrator role only enabled subscribers can be subscribed, and each one is
    /// added to the owner's colleagues.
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
        FindOwned(id);
        var owner = _impersonate.GetCurrentUser();
        var isAdministrator = IsAdministrator(owner);
        var changes = new List<(int UserId, bool IsSubscribed)>();
        var colleagues = new List<int>();
        foreach (var subscriber in subscribers)
        {
            Entities.User? user;
            if (subscriber.UserId != 0)
                user = _userService.FindById(subscriber.UserId) ?? throw new BadRequestException("The user does not exist");
            else
            {
                if (String.IsNullOrWhiteSpace(subscriber.Email)) throw new BadRequestException("A subscriber needs a user id or an email");
                user = _userService.FindByEmail(subscriber.Email.Trim()).FirstOrDefault()
                    ?? throw new BadRequestException($"No user has the email '{subscriber.Email.Trim()}'");
            }

            // Anyone can be unsubscribed; only an administrator can subscribe a user who is not an enabled subscriber.
            if (subscriber.IsSubscribed && user.Id != owner.Id)
            {
                if (!isAdministrator && (!user.IsEnabled || !user.Roles.Split(',').Contains($"[{ClientRole.Subscriber.GetName()}]")))
                    throw new BadRequestException($"'{subscriber.Email ?? user.Email}' is not an enabled subscriber");
                colleagues.Add(user.Id);
            }
            changes.Add((user.Id, subscriber.IsSubscribed));
        }
        // Subscribing someone by email adds them to the owner's colleagues.
        colleagues.ForEach(colleagueId => _service.EnsureColleague(owner.Id, colleagueId));
        var result = _service.UpdateSubscribers(id, changes);
        return new JsonResult(new LiveKeywordGroupModel(result));
    }

    /// <summary>
    /// Unsubscribe the current user from a group.
    /// </summary>
    [HttpPut("{id}/unsubscribe")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(LiveKeywordGroupModel), (int)HttpStatusCode.OK)]
    [SwaggerOperation(Tags = new[] { "LiveKeywordGroup" })]
    public IActionResult Unsubscribe(int id)
    {
        var user = _impersonate.GetCurrentUser();
        var result = _service.UpdateSubscribers(id, new[] { (user.Id, false) });
        return new JsonResult(new LiveKeywordGroupModel(result));
    }
    #endregion

    #region Methods
    private static bool IsAdministrator(Entities.User user)
    {
        return user.Roles.Split(',').Contains($"[{ClientRole.Administrator.GetName()}]");
    }

    private Entities.LiveKeywordGroup FindOwned(int id)
    {
        var user = _impersonate.GetCurrentUser();
        var group = _service.FindWithSubscribers(id) ?? throw new NoContentException("Live keyword group does not exist");
        if (group.OwnerId != user.Id) throw new NotAuthorizedException("Only the owner can change this keyword group");
        return group;
    }
    #endregion
}
