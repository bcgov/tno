using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TNO.API.Features;
using TNO.API.Helpers;
using TNO.DAL.Services;

namespace TNO.API.Filters;

/// <summary>Requires access to a subscriber feature in addition to the endpoint's role authorization.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SubscriberFeatureAttribute : Attribute, IAuthorizationFilter
{
    private readonly string _feature;

    /// <summary>Creates a feature authorization filter.</summary>
    /// <param name="feature">The feature identifier.</param>
    public SubscriberFeatureAttribute(string feature) => _feature = feature;

    /// <summary>Rejects requests when the current user cannot access the feature.</summary>
    /// <param name="context">The current authorization context.</param>
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
            return;
        }
        var services = context.HttpContext.RequestServices;
        var settings = services.GetRequiredService<ISettingService>();
        var user = services.GetRequiredService<IImpersonationHelper>().GetCurrentUser();
        if (!SubscriberFeatures.Allows(settings.FindByName(SubscriberFeatures.SettingName), _feature, user))
            context.Result = new ForbidResult();
    }
}
