using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TNO.API.Keycloak;
using TNO.Keycloak;

namespace TNO.API.SignalR;

/// <summary>
/// The MessageHub class, provides the SignalR hub to control messages.
/// </summary>
[Authorize]
public class MessageHub : Hub
{
    #region Variables
    private readonly IKeycloakHelper _keycloakHelper;
    private readonly IAuthorizationService _authorizationService;

    /// <summary>
    /// Rooms with this prefix carry live event transcripts and require a subscriber, editor or administrator role.
    /// </summary>
    private const string LiveEventRoomPrefix = "live-event-";
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a MessageHub, initializes with specified parameters.
    /// </summary>
    /// <param name="keycloakHelper"></param>
    /// <param name="authorizationService"></param>
    public MessageHub(IKeycloakHelper keycloakHelper, IAuthorizationService authorizationService)
    {
        _keycloakHelper = keycloakHelper;
        _authorizationService = authorizationService;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Allows a user to join a group for messages.
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    [HubMethodName("JoinRoom")]
    public async Task JoinRoomAsync(string name)
    {
        if (name.StartsWith(LiveEventRoomPrefix, StringComparison.Ordinal))
        {
            var user = this.Context.User ?? throw new HubException("Not authorized to join this room");
            var result = await _authorizationService.AuthorizeAsync(user, null,
                new KeycloakClientRoleRequirement(ClientRole.Subscriber, ClientRole.Editor, ClientRole.Administrator));
            if (!result.Succeeded) throw new HubException("Not authorized to join this room");
        }
        await this.Groups.AddToGroupAsync(this.Context.ConnectionId, name);
    }

    /// <summary>
    /// Provides way for user to leave a group.
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    [HubMethodName("LeaveRoom")]
    public Task LeaveRoomAsync(string name)
    {
        return this.Groups.RemoveFromGroupAsync(this.Context.ConnectionId, name);
    }

    /// <summary>
    /// Returns the message sent
    /// </summary>
    /// <param name="target"></param>
    /// <param name="message"></param>
    /// <returns></returns>
    [HubMethodName("ping")]
    public Task PingAsync(string target, object message)
    {
        return this.Clients.Caller.SendAsync(target, message);
    }

    /// <summary>
    /// Logout all devices connected to one account.
    /// </summary>
    /// <param name="username"></param>
    /// <param name="deviceKey"></param>
    /// <returns></returns>
    [HubMethodName("logout")]
    public Task LogoutAsync(string username, string? deviceKey = null)
    {
        if (this.Context.User != null)
            _keycloakHelper.RemoveOtherLocations(this.Context.User, deviceKey);
        return this.Clients.User(username).SendAsync("Logout");
    }
    #endregion
}
