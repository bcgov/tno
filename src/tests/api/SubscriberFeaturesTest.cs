using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TNO.API.Areas.Subscriber.Controllers;
using TNO.API.Features;
using TNO.API.Filters;
using TNO.API.Helpers;
using TNO.DAL.Services;
using TNO.Entities;
using Xunit;

namespace TNO.Test.API;

/// <summary>Feature access is opt-out by default, and configured role and user grants are additive.</summary>
public class SubscriberFeaturesTest
{
    private static User Subscriber(int id = 1, string roles = "[subscriber]") =>
        new("subscriber", "subscriber@example.com") { Id = id, Roles = roles, IsEnabled = true };

    [Theory]
    [InlineData(true, "[]", "[]", true)]
    [InlineData(false, "[]", "[]", false)]
    [InlineData(true, "[\"subscriber\"]", "[]", true)]
    [InlineData(true, "[\"administrator\"]", "[]", false)]
    [InlineData(true, "[\"administrator\"]", "[1]", true)]
    [InlineData(true, "[]", "[2]", false)]
    [InlineData(false, "[\"subscriber\"]", "[1]", false)]
    public void EnabledAndRoleOrUserAccess(bool enabled, string roles, string users, bool expected)
    {
        var setting = new Setting(SubscriberFeatures.SettingName,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                liveEvents = new
                {
                    enabled,
                    roles = System.Text.Json.JsonSerializer.Deserialize<string[]>(roles),
                    userIds = System.Text.Json.JsonSerializer.Deserialize<int[]>(users),
                },
            }));
        Assert.Equal(expected, SubscriberFeatures.Allows(setting, "liveEvents", Subscriber()));
    }

    [Fact]
    public void MissingConfigurationPreservesExistingAccessButNotDisabledAccounts()
    {
        Assert.True(SubscriberFeatures.Allows(null, "pressGallery", Subscriber()));
        Assert.True(SubscriberFeatures.Allows(new Setting(SubscriberFeatures.SettingName, "{}"), "amAnalysis", Subscriber()));
        var user = Subscriber();
        user.IsEnabled = false;
        Assert.False(SubscriberFeatures.Allows(null, "liveEvents", user));
        Assert.False(SubscriberFeatures.Allows(null, "unknown", Subscriber()));
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("[]")]
    [InlineData("{\"liveEvents\":null}")]
    [InlineData("{\"liveEvents\":{\"enabled\":true,\"roles\":\"subscriber\",\"userIds\":[]}}")]
    [InlineData("{\"liveEvents\":{\"enabled\":true,\"roles\":[],\"userIds\":[\"1\"]}}")]
    public void MalformedSettingsNeverGrantAccess(string json)
    {
        Assert.False(SubscriberFeatures.Allows(new Setting(SubscriberFeatures.SettingName, json), "liveEvents", Subscriber()));
    }

    [Fact]
    public void AuthorizationUsesCurrentImpersonatedUserAndRejectsDirectApiAccess()
    {
        var settings = new Mock<ISettingService>();
        settings.Setup(s => s.FindByName(SubscriberFeatures.SettingName)).Returns(
            new Setting(SubscriberFeatures.SettingName, """{"liveEvents":{"enabled":true,"roles":[],"userIds":[2]}}"""));
        var impersonation = new Mock<IImpersonationHelper>();
        impersonation.Setup(i => i.GetCurrentUser()).Returns(Subscriber(1));
        using var services = new ServiceCollection()
            .AddSingleton(settings.Object).AddSingleton(impersonation.Object).BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], "test")),
        };
        var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), []);
        new SubscriberFeatureAttribute("liveEvents").OnAuthorization(context);
        Assert.IsType<ForbidResult>(context.Result);
        impersonation.Setup(i => i.GetCurrentUser()).Returns(Subscriber(2));
        var allowed = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), []);
        new SubscriberFeatureAttribute("liveEvents").OnAuthorization(allowed);
        Assert.Null(allowed.Result);
    }

    [Fact]
    public void AvailabilityReturnsOnlyBooleansNotAccessLists()
    {
        var settings = new Mock<ISettingService>();
        var impersonation = new Mock<IImpersonationHelper>();
        impersonation.Setup(i => i.GetCurrentUser()).Returns(Subscriber());
        var result = new FeatureController(settings.Object, impersonation.Object).Find();
        var values = Assert.IsType<Dictionary<string, bool>>(Assert.IsType<JsonResult>(result).Value);
        Assert.Equal(5, values.Count);
        Assert.All(values.Values, value => Assert.True(value));
    }

    [Theory]
    [InlineData(typeof(LiveEventController), "liveEvents")]
    [InlineData(typeof(LiveKeywordGroupController), "liveEvents")]
    [InlineData(typeof(AIController), "aiAnalysis")]
    [InlineData(typeof(AVOverviewController), "eveningOverview")]
    public void DedicatedControllersRequireFeatureAuthorization(Type controller, string feature)
    {
        Assert.Contains(feature, SubscriberFeatures.Keys);
        Assert.Single(controller.GetCustomAttributes(typeof(SubscriberFeatureAttribute), true));
    }
}
