using Microsoft.AspNetCore.Mvc;
using TNO.API.Features;
using TNO.API.Helpers;
using TNO.DAL.Services;
using TNO.Keycloak;

namespace TNO.API.Areas.Subscriber.Controllers;

/// <summary>Returns feature availability for the current subscriber without exposing access lists.</summary>
[ClientRoleAuthorize(ClientRole.Subscriber)]
[ApiController]
[Area("subscriber")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/features")]
[Route("api/[area]/features")]
[Route("v{version:apiVersion}/[area]/features")]
[Route("[area]/features")]
public class FeatureController : ControllerBase
{
    private readonly ISettingService _settings;
    private readonly IImpersonationHelper _impersonation;

    /// <summary>Creates the feature availability controller.</summary>
    /// <param name="settings">The settings service.</param>
    /// <param name="impersonation">The current-user resolver.</param>
    public FeatureController(ISettingService settings, IImpersonationHelper impersonation)
    {
        _settings = settings;
        _impersonation = impersonation;
    }

    /// <summary>Gets the feature availability for the current user.</summary>
    /// <returns>A feature identifier to availability map.</returns>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(Dictionary<string, bool>), StatusCodes.Status200OK)]
    public IActionResult Find()
    {
        var user = _impersonation.GetCurrentUser();
        var setting = _settings.FindByName(SubscriberFeatures.SettingName);
        return new JsonResult(SubscriberFeatures.Keys.ToDictionary(key => key, key => SubscriberFeatures.Allows(setting, key, user)));
    }
}
