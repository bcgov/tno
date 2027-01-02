using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using TNO.API.Areas.Subscriber.Controllers;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.API.Middleware;
using TNO.Core.Extensions;
using TNO.Core.Html;
using TNO.Core.Storage;
using TNO.DAL.Config;
using TNO.DAL.Services;
using TNO.Elastic;
using TNO.Entities;
using TNO.Entities.Models;
using TNO.Kafka;
using TNO.Kafka.SignalR;
using TNO.Keycloak;
using Xunit;

namespace TNO.Test.API;

/// <summary>
/// Adding and updating subscriber content, sent through the API's own routing, authorization and error handling.
/// The body and summary are saved as the rich text policy returns them; the headline and byline are saved as given.
/// The user and content services are stand-ins, nothing is stored or published.
/// </summary>
public class SubscriberContentHtmlTest : IAsyncLifetime
{
    #region Variables
    private const string ContentsPath = "/api/subscriber/contents";
    private const string UserHeader = "X-Test-User";
    private const string RolesHeader = "X-Test-Roles";
    private const long ContentId = 99;

    /// <summary>
    /// Text that holds characters HTML would encode, and no markup.
    /// </summary>
    private const string PlainText = "AT&T growth <2%";

    /// <summary>
    /// An article with formatting the rich text policy keeps.
    /// </summary>
    private const string CleanBody = "<p>Quarterly <strong>results</strong> and <em>outlook</em>.</p><ul><li>Revenue</li><li>Costs</li></ul>";

    /// <summary>
    /// An article with an event attribute, a frame, a form and a style element, which the rich text policy removes.
    /// </summary>
    private const string UnsupportedBody = "<p onclick=\"count()\">Morning briefing</p>"
        + "<iframe src=\"https://example.com/frame\"></iframe>"
        + "<form action=\"https://example.com/form\"><input name=\"q\"></form>"
        + "<style>p { color: red; }</style>"
        + "<p>Closing note</p>";

    /// <summary>
    /// A summary with an event attribute on an image, which the rich text policy removes.
    /// </summary>
    private const string UnsupportedSummary = "<p>Summary <img src=\"https://example.com/chart.png\" alt=\"Chart\" onload=\"count()\"></p>";

    private static readonly string SubscriberRole = ClientRole.Subscriber.GetName()!;
    private static readonly User Owner = new("owner", "owner@example.com") { Id = 7 };
    private static readonly User Colleague = new("colleague", "colleague@example.com") { Id = 8 };
    private static readonly User Reader = new("reader", "reader@example.com") { Id = 9 };

    private readonly Mock<IContentService> _contents = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private Content? _saved;
    #endregion

    #region Setup
    /// <summary>
    /// Signs a request in from two headers, so that each test chooses who is calling.
    /// A request without the user header is not signed in.
    /// </summary>
    private sealed class HeaderAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var username = this.Request.Headers[UserHeader].ToString();
            if (String.IsNullOrEmpty(username)) return Task.FromResult(AuthenticateResult.NoResult());

            var claims = new List<Claim> { new("username", username) };
            claims.AddRange(this.Request.Headers[RolesHeader].ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(role => new Claim("client_roles", role)));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, this.Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, this.Scheme.Name)));
        }
    }

    /// <summary>
    /// Limits the application to the controller under test.
    /// </summary>
    private sealed class ContentControllerOnly : ControllerFeatureProvider
    {
        protected override bool IsController(System.Reflection.TypeInfo typeInfo) => typeInfo.AsType() == typeof(ContentController);
    }

    /// <summary>
    /// Start the API pipeline (error handling, routing, authentication, authorization, controllers) on a free local port.
    /// The content service keeps the last content it is given to save.
    /// </summary>
    /// <returns></returns>
    public async ValueTask InitializeAsync()
    {
        var users = new Mock<IUserService>();
        users.Setup(x => x.FindByUsername(Owner.Username)).Returns(Owner);
        users.Setup(x => x.FindByUsername(Colleague.Username)).Returns(Colleague);

        _contents.Setup(x => x.AddAndSave(It.IsAny<Content>())).Returns((Content content) => { content.Id = ContentId; _saved = content; return content; });
        _contents.Setup(x => x.UpdateAndSave(It.IsAny<Content>())).Returns((Content content) => { _saved = content; return content; });

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddLogging();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddTransient(s => s.GetRequiredService<IHttpContextAccessor>().HttpContext?.User ?? new ClaimsPrincipal());
        builder.Services.AddControllers()
            .ConfigureApplicationPartManager(manager =>
            {
                manager.ApplicationParts.Clear();
                manager.ApplicationParts.Add(new AssemblyPart(typeof(ContentController).Assembly));
                foreach (var provider in manager.FeatureProviders.OfType<ControllerFeatureProvider>().ToArray())
                    manager.FeatureProviders.Remove(provider);
                manager.FeatureProviders.Add(new ContentControllerOnly());
            })
            // The API reads and writes enumerations by name.
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddApiVersioning(options =>
        {
            options.AssumeDefaultVersionWhenUnspecified = true;
            options.ApiVersionReader = new HeaderApiVersionReader("api-version");
        }).AddMvc();

        // The same role handler and policy provider the API registers.
        builder.Services.AddSingleton<IAuthorizationHandler, KeycloakClientRoleHandler>();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, ClientRoleAuthorizationPolicyProvider>();
        builder.Services.AddAuthorization();
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>("Test", null);

        builder.Services.AddScoped<IImpersonationHelper, ImpersonationHelper>();
        builder.Services.AddSingleton(users.Object);
        builder.Services.AddSingleton(_contents.Object);
        builder.Services.AddSingleton(Mock.Of<IS3StorageService>());
        builder.Services.AddSingleton(Mock.Of<IFileReferenceService>());
        builder.Services.AddSingleton(Mock.Of<INotificationService>());
        builder.Services.AddSingleton(Mock.Of<IKafkaMessenger>());
        builder.Services.AddSingleton(Options.Create(new KafkaHubConfig()));
        builder.Services.AddSingleton(Options.Create(new ElasticOptions()));
        builder.Services.AddSingleton(Options.Create(new KafkaOptions()));
        builder.Services.AddSingleton(Options.Create(new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        builder.Services.AddSingleton(Options.Create(new StorageOptions()));

        _app = builder.Build();
        _app.UseMiddleware<ErrorHandlingMiddleware>();
        _app.UseRouting();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapControllers();
        await _app.StartAsync(TestContext.Current.CancellationToken);

        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    /// <summary>
    /// Stop the API pipeline.
    /// </summary>
    /// <returns></returns>
    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }
    #endregion

    #region Helpers
    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, User user, JsonObject content)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(content) };
        request.Headers.Add(UserHeader, user.Username);
        request.Headers.Add(RolesHeader, SubscriberRole);
        return _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private Task<HttpResponseMessage> AddAsync(JsonObject content, User user)
        => SendAsync(HttpMethod.Post, ContentsPath, user, content);

    private Task<HttpResponseMessage> UpdateAsync(JsonObject content, User user)
        => SendAsync(HttpMethod.Put, $"{ContentsPath}/{ContentId}", user, content);

    /// <summary>
    /// A version of the content for the specified user, as the subscriber design sends it.
    /// </summary>
    private static JsonObject NewVersion(User user, string headline, string byline, string summary, string body) => new()
    {
        ["ownerId"] = user.Id,
        ["headline"] = headline,
        ["byline"] = byline,
        ["edition"] = "",
        ["section"] = "",
        ["page"] = "",
        ["summary"] = summary,
        ["body"] = body,
        ["sourceUrl"] = "",
        ["isPrivate"] = false,
    };

    /// <summary>
    /// The content the subscriber design sends when a user adds or edits their own story.
    /// </summary>
    private static JsonObject NewContent(string headline, string byline, string summary, string body, JsonObject? versions = null) => new()
    {
        ["id"] = 0,
        ["status"] = "Published",
        ["contentType"] = "Internet",
        ["uid"] = "",
        ["sourceUrl"] = "",
        ["licenseId"] = 1,
        ["mediaTypeId"] = 1,
        ["otherSource"] = "Manual source",
        ["headline"] = headline,
        ["byline"] = byline,
        ["summary"] = summary,
        ["body"] = body,
        ["isHidden"] = false,
        ["isApproved"] = true,
        ["isPrivate"] = true,
        ["actions"] = new JsonArray(),
        ["tags"] = new JsonArray(),
        ["labels"] = new JsonArray(),
        ["topics"] = new JsonArray(),
        ["tonePools"] = new JsonArray(),
        ["quotes"] = new JsonArray(),
        ["versions"] = versions ?? new JsonObject(),
    };

    /// <summary>
    /// The content as the content service holds it before the update.
    /// </summary>
    private void SetupExisting(User owner)
    {
        var existing = new Content("", "Stored headline", "Manual source", null, ContentType.Internet, 1, 1, owner.Id)
        {
            Id = ContentId,
            Body = "<p>Stored body.</p>",
        };
        _contents.Setup(x => x.FindById(ContentId)).Returns(existing);
    }

    private static JsonObject WithId(JsonObject content)
    {
        content["id"] = ContentId;
        content["version"] = 1;
        return content;
    }

    private static void AssertVersion(ContentVersion version, string headline, string byline, string summary, string body)
    {
        Assert.Equal(headline, version.Headline);
        Assert.Equal(byline, version.Byline);
        Assert.Equal(summary, version.Summary);
        Assert.Equal(body, version.Body);
    }
    #endregion

    #region Add
    [Fact]
    public async Task Add_UnsupportedMarkup_IsRemovedFromBodyAndSummary()
    {
        using var response = await AddAsync(NewContent(PlainText, PlainText, UnsupportedSummary, UnsupportedBody), Owner);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(_saved);
        Assert.Equal(HtmlPolicy.SanitizeRichText(UnsupportedBody), _saved.Body);
        Assert.Equal(HtmlPolicy.SanitizeRichText(UnsupportedSummary), _saved.Summary);
        Assert.Contains("Morning briefing", _saved.Body);
        Assert.Contains("Closing note", _saved.Body);
        Assert.DoesNotContain("onclick", _saved.Body);
        Assert.DoesNotContain("<iframe", _saved.Body);
        Assert.DoesNotContain("<form", _saved.Body);
        Assert.DoesNotContain("<style", _saved.Body);
        Assert.DoesNotContain("onload", _saved.Summary);
        Assert.Contains("<img", _saved.Summary);
    }

    [Fact]
    public async Task Add_CleanInput_IsStoredUnchanged()
    {
        Assert.Equal(CleanBody, HtmlPolicy.SanitizeRichText(CleanBody));

        using var response = await AddAsync(NewContent("Quarterly results", "Staff writer", "", CleanBody), Owner);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(_saved);
        Assert.Equal(CleanBody, _saved.Body);
        Assert.Equal("", _saved.Summary);
        Assert.Equal("Quarterly results", _saved.Headline);
        Assert.Equal("Staff writer", _saved.Byline);
    }

    [Fact]
    public async Task Add_HeadlineAndByline_AreStoredAsGiven()
    {
        var versions = new JsonObject { [Owner.Id.ToString()] = NewVersion(Owner, PlainText, PlainText, CleanBody, CleanBody) };

        using var response = await AddAsync(NewContent(PlainText, PlainText, "", CleanBody, versions), Owner);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(_saved);
        Assert.Equal(PlainText, _saved.Headline);
        Assert.Equal(PlainText, _saved.Byline);
        AssertVersion(_saved.Versions[Owner.Id], PlainText, PlainText, CleanBody, CleanBody);
    }

    [Fact]
    public async Task Add_CallersVersion_IsCleanedTheSameWay()
    {
        var versions = new JsonObject { [Owner.Id.ToString()] = NewVersion(Owner, PlainText, PlainText, UnsupportedSummary, UnsupportedBody) };

        using var response = await AddAsync(NewContent("Quarterly results", "", "", CleanBody, versions), Owner);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(_saved);
        AssertVersion(_saved.Versions[Owner.Id], PlainText, PlainText,
            HtmlPolicy.SanitizeRichText(UnsupportedSummary), HtmlPolicy.SanitizeRichText(UnsupportedBody));
    }

    [Fact]
    public async Task Add_OtherUsersVersions_AreCleanedTheSameWay()
    {
        var versions = new JsonObject
        {
            [Colleague.Id.ToString()] = NewVersion(Colleague, PlainText, PlainText, UnsupportedSummary, UnsupportedBody),
            [Reader.Id.ToString()] = NewVersion(Reader, "Quarterly results", "Staff writer", CleanBody, CleanBody),
        };

        using var response = await AddAsync(NewContent("Quarterly results", "", "", CleanBody, versions), Owner);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(_saved);
        AssertVersion(_saved.Versions[Colleague.Id], PlainText, PlainText,
            HtmlPolicy.SanitizeRichText(UnsupportedSummary), HtmlPolicy.SanitizeRichText(UnsupportedBody));
        AssertVersion(_saved.Versions[Reader.Id], "Quarterly results", "Staff writer", CleanBody, CleanBody);
    }
    #endregion

    #region Update
    [Fact]
    public async Task Update_ByOwner_OtherUsersVersions_AreCleanedTheSameWay()
    {
        SetupExisting(Owner);
        var versions = new JsonObject
        {
            [Colleague.Id.ToString()] = NewVersion(Colleague, PlainText, PlainText, UnsupportedSummary, UnsupportedBody),
            [Reader.Id.ToString()] = NewVersion(Reader, "Quarterly results", "Staff writer", CleanBody, CleanBody),
        };

        using var response = await UpdateAsync(WithId(NewContent("Quarterly results", "", "", CleanBody, versions)), Owner);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(_saved);
        AssertVersion(_saved.Versions[Colleague.Id], PlainText, PlainText,
            HtmlPolicy.SanitizeRichText(UnsupportedSummary), HtmlPolicy.SanitizeRichText(UnsupportedBody));
        AssertVersion(_saved.Versions[Reader.Id], "Quarterly results", "Staff writer", CleanBody, CleanBody);
    }

    [Fact]
    public async Task Update_ByOwner_UnsupportedMarkup_IsRemovedFromBodyAndSummary()
    {
        SetupExisting(Owner);

        using var response = await UpdateAsync(WithId(NewContent(PlainText, PlainText, UnsupportedSummary, UnsupportedBody)), Owner);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(_saved);
        Assert.Equal(HtmlPolicy.SanitizeRichText(UnsupportedBody), _saved.Body);
        Assert.Equal(HtmlPolicy.SanitizeRichText(UnsupportedSummary), _saved.Summary);
        Assert.DoesNotContain("onclick", _saved.Body);
        Assert.DoesNotContain("<iframe", _saved.Body);
    }

    [Fact]
    public async Task Update_ByOwner_CleanInput_IsStoredUnchanged()
    {
        SetupExisting(Owner);

        using var response = await UpdateAsync(WithId(NewContent("Quarterly results", "Staff writer", CleanBody, CleanBody)), Owner);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(_saved);
        Assert.Equal(CleanBody, _saved.Body);
        Assert.Equal(CleanBody, _saved.Summary);
    }

    [Fact]
    public async Task Update_ByOwner_HeadlineAndByline_AreStoredAsGiven()
    {
        SetupExisting(Owner);
        var versions = new JsonObject { [Owner.Id.ToString()] = NewVersion(Owner, PlainText, PlainText, UnsupportedSummary, UnsupportedBody) };

        using var response = await UpdateAsync(WithId(NewContent(PlainText, PlainText, "", CleanBody, versions)), Owner);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(_saved);
        Assert.Equal(PlainText, _saved.Headline);
        Assert.Equal(PlainText, _saved.Byline);
        AssertVersion(_saved.Versions[Owner.Id], PlainText, PlainText,
            HtmlPolicy.SanitizeRichText(UnsupportedSummary), HtmlPolicy.SanitizeRichText(UnsupportedBody));
    }

    [Fact]
    public async Task Update_ByColleague_TheirVersion_IsCleanedTheSameWay()
    {
        SetupExisting(Owner);
        var versions = new JsonObject { [Colleague.Id.ToString()] = NewVersion(Colleague, PlainText, PlainText, UnsupportedSummary, UnsupportedBody) };

        using var response = await UpdateAsync(WithId(NewContent("Stored headline", "", "", "<p>Stored body.</p>", versions)), Colleague);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(_saved);
        Assert.Equal("Stored headline", _saved.Headline);
        AssertVersion(_saved.Versions[Colleague.Id], PlainText, PlainText,
            HtmlPolicy.SanitizeRichText(UnsupportedSummary), HtmlPolicy.SanitizeRichText(UnsupportedBody));
    }

    [Fact]
    public async Task Update_ByColleague_CleanVersion_IsStoredUnchanged()
    {
        SetupExisting(Owner);
        var versions = new JsonObject { [Colleague.Id.ToString()] = NewVersion(Colleague, "Quarterly results", "Staff writer", CleanBody, CleanBody) };

        using var response = await UpdateAsync(WithId(NewContent("Stored headline", "", "", "<p>Stored body.</p>", versions)), Colleague);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(_saved);
        AssertVersion(_saved.Versions[Colleague.Id], "Quarterly results", "Staff writer", CleanBody, CleanBody);
    }
    #endregion
}
