using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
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
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using TNO.API.Areas.Subscriber.Controllers;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.API.Middleware;
using TNO.Core.Extensions;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Keycloak;
using Xunit;

namespace TNO.Test.API;

/// <summary>
/// Transcript requests from the subscriber design, sent through the API's own routing, authorization and error handling.
/// The user, content and work order services are stand-ins, nothing is stored or published.
/// </summary>
public class SubscriberTranscriptRequestTest : IAsyncLifetime
{
    #region Variables
    private const string Path = "/api/subscriber/work/orders/transcribe/";
    private const string UserHeader = "X-Test-User";
    private const string RolesHeader = "X-Test-Roles";
    private const string NotificationTopic = "notify";
    private const int ConfirmationNotificationId = 12;
    private const long ContentId = 501;

    private static readonly string SubscriberRole = ClientRole.Subscriber.GetName()!;
    private static readonly User Owner = new("owner", "owner@example.com") { Id = 42 };
    private static readonly User Reader = new("reader", "reader@example.com") { Id = 7 };

    private readonly Mock<IContentService> _contents = new();
    private readonly Mock<IWorkOrderHelper> _workOrders = new();
    private readonly Mock<IKafkaMessenger> _kafka = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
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
    private sealed class WorkOrderControllerOnly : ControllerFeatureProvider
    {
        protected override bool IsController(System.Reflection.TypeInfo typeInfo) => typeInfo.AsType() == typeof(WorkOrderController);
    }

    /// <summary>
    /// Start the API pipeline (error handling, routing, authentication, authorization, controllers) on a free local port.
    /// </summary>
    /// <returns></returns>
    public async ValueTask InitializeAsync()
    {
        var users = new Mock<IUserService>();
        users.Setup(x => x.FindByUsername(Owner.Username)).Returns(Owner);
        users.Setup(x => x.FindByUsername(Reader.Username)).Returns(Reader);

        var settings = new Mock<ISettingService>();
        settings.Setup(x => x.FindByName("TranscriptRequestConfirmationId"))
            .Returns(new Setting("TranscriptRequestConfirmationId", $"{ConfirmationNotificationId}"));

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddLogging();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddTransient(s => s.GetRequiredService<IHttpContextAccessor>().HttpContext?.User ?? new ClaimsPrincipal());
        builder.Services.AddControllers().ConfigureApplicationPartManager(manager =>
        {
            manager.ApplicationParts.Clear();
            manager.ApplicationParts.Add(new AssemblyPart(typeof(WorkOrderController).Assembly));
            foreach (var provider in manager.FeatureProviders.OfType<ControllerFeatureProvider>().ToArray())
                manager.FeatureProviders.Remove(provider);
            manager.FeatureProviders.Add(new WorkOrderControllerOnly());
        });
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
        builder.Services.AddSingleton(settings.Object);
        builder.Services.AddSingleton(_contents.Object);
        builder.Services.AddSingleton(_workOrders.Object);
        builder.Services.AddSingleton(_kafka.Object);
        builder.Services.AddSingleton(Mock.Of<IWorkOrderService>());
        builder.Services.AddSingleton(Options.Create(new KafkaOptions { NotificationTopic = NotificationTopic }));
        builder.Services.AddSingleton(Options.Create(new ApiOptions { TranscriptRequestConfirmationKey = "TranscriptRequestConfirmationId" }));
        builder.Services.AddSingleton(Options.Create(new JsonSerializerOptions(JsonSerializerDefaults.Web)));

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
    /// <summary>
    /// Audio content with a file, which is content a transcript can be requested for.
    /// </summary>
    private Content SetupContent(bool isPrivate = false, int? ownerId = null, Action<Content>? configure = null)
    {
        var content = new Content("transcript-request", "Morning interview", "Radio", ContentType.AudioVideo, 1, 1, ownerId)
        {
            Id = ContentId,
            IsPrivate = isPrivate,
        };
        content.FileReferences.Add(new FileReference(ContentId, "audio/mpeg", "interview.mp3"));
        configure?.Invoke(content);
        _contents.Setup(x => x.FindById(ContentId, true)).Returns(content);
        return content;
    }

    /// <summary>
    /// The work order the helper answers with when it is asked for a transcript.
    /// </summary>
    private void SetupWorkOrder(WorkOrderStatus status, User requestor)
    {
        _workOrders.Setup(x => x.RequestTranscriptionAsync(ContentId, It.IsAny<User>(), false))
            .ReturnsAsync(new WorkOrder(WorkOrderType.Transcription, requestor.Id, "", ContentId, "Morning interview") { Id = 900, Status = status });
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, User? user = null, string? roles = null, long contentId = ContentId)
    {
        var request = new HttpRequestMessage(method, $"{Path}{contentId}");
        if (user != null)
        {
            request.Headers.Add(UserHeader, user.Username);
            request.Headers.Add(RolesHeader, roles ?? SubscriberRole);
        }
        return _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private Task<HttpResponseMessage> RequestTranscriptAsync(User? user = null, string? roles = null, long contentId = ContentId)
        => SendAsync(HttpMethod.Post, user, roles, contentId);

    private void VerifyNothingRequested()
    {
        _workOrders.Verify(x => x.RequestTranscriptionAsync(It.IsAny<long>(), It.IsAny<User>(), It.IsAny<bool>()), Times.Never);
        _kafka.Verify(x => x.SendMessageAsync(It.IsAny<string>(), It.IsAny<NotificationRequestModel>()), Times.Never);
    }
    #endregion

    #region Tests
    [Fact]
    public async Task Subscriber_PublicContent_IsRequestedForTheCaller()
    {
        SetupContent(ownerId: Owner.Id);
        SetupWorkOrder(WorkOrderStatus.Submitted, Reader);

        using var response = await RequestTranscriptAsync(Reader);

        Assert.True(response.IsSuccessStatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(ContentId, body.RootElement.GetProperty("contentId").GetInt64());
        Assert.Equal(Reader.Id, body.RootElement.GetProperty("requestorId").GetInt32());
        _workOrders.Verify(x => x.RequestTranscriptionAsync(ContentId, It.Is<User>(u => u.Id == Reader.Id), false), Times.Once);
    }

    [Fact]
    public async Task Owner_PrivateContent_IsRequestedForTheCaller()
    {
        SetupContent(isPrivate: true, ownerId: Owner.Id);
        SetupWorkOrder(WorkOrderStatus.Submitted, Owner);

        using var response = await RequestTranscriptAsync(Owner);

        Assert.True(response.IsSuccessStatusCode);
        _workOrders.Verify(x => x.RequestTranscriptionAsync(ContentId, It.Is<User>(u => u.Id == Owner.Id), false), Times.Once);
    }

    [Fact]
    public async Task Request_SendsConfirmationToTheRequestor()
    {
        SetupContent();
        SetupWorkOrder(WorkOrderStatus.Submitted, Reader);

        using var response = await RequestTranscriptAsync(Reader);

        Assert.True(response.IsSuccessStatusCode);
        _kafka.Verify(x => x.SendMessageAsync(NotificationTopic, It.Is<NotificationRequestModel>(r =>
            r.NotificationId == ConfirmationNotificationId && r.ContentId == ContentId && r.RequestorId == Reader.Id && r.To == Reader.Email)), Times.Once);
    }

    /// <summary>
    /// The answer follows the status of the work order the helper returns:
    /// one that is submitted, in progress or completed is already reported, any other is OK.
    /// </summary>
    [Theory]
    [InlineData(WorkOrderStatus.Submitted, HttpStatusCode.AlreadyReported)]
    [InlineData(WorkOrderStatus.InProgress, HttpStatusCode.AlreadyReported)]
    [InlineData(WorkOrderStatus.Completed, HttpStatusCode.AlreadyReported)]
    [InlineData(WorkOrderStatus.Cancelled, HttpStatusCode.OK)]
    [InlineData(WorkOrderStatus.Failed, HttpStatusCode.OK)]
    public async Task Response_FollowsTheWorkOrderStatus(WorkOrderStatus status, HttpStatusCode expected)
    {
        SetupContent();
        SetupWorkOrder(status, Reader);

        using var response = await RequestTranscriptAsync(Reader);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ApprovedTranscript_IsAlreadyReported()
    {
        SetupContent(configure: content => content.IsApproved = true);

        using var response = await RequestTranscriptAsync(Reader);

        Assert.Equal(HttpStatusCode.AlreadyReported, response.StatusCode);
        VerifyNothingRequested();
    }

    [Fact]
    public async Task SourceWithTranscriptsTurnedOff_CannotBeRequested()
    {
        SetupContent(configure: content => content.Source = new Source("Radio", "RADIO", 1) { DisableTranscribe = true });

        using var response = await RequestTranscriptAsync(Reader);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        VerifyNothingRequested();
    }

    [Fact]
    public async Task NotSignedIn_IsUnauthorized()
    {
        SetupContent();

        using var response = await RequestTranscriptAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        _contents.Verify(x => x.FindById(It.IsAny<long>(), It.IsAny<bool>()), Times.Never);
        VerifyNothingRequested();
    }

    [Fact]
    public async Task SignedInWithoutTheSubscriberRole_IsForbidden()
    {
        SetupContent();

        using var response = await RequestTranscriptAsync(Reader, roles: "");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        _contents.Verify(x => x.FindById(It.IsAny<long>(), It.IsAny<bool>()), Times.Never);
        VerifyNothingRequested();
    }

    [Theory]
    [InlineData(42)]
    [InlineData(null)]
    public async Task PrivateContentOfAnotherOwner_IsForbidden(int? ownerId)
    {
        SetupContent(isPrivate: true, ownerId: ownerId);

        using var response = await RequestTranscriptAsync(Reader);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        VerifyNothingRequested();
    }

    [Fact]
    public async Task PrivateContentWithTranscriptsTurnedOff_IsForbiddenForAnotherUser()
    {
        SetupContent(isPrivate: true, ownerId: Owner.Id, configure: content => content.Source = new Source("Radio", "RADIO", 1) { DisableTranscribe = true });

        using var response = await RequestTranscriptAsync(Reader);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task MissingContent_IsNotFound()
    {
        using var response = await RequestTranscriptAsync(Reader, contentId: 404404);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        VerifyNothingRequested();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Get_IsNotARouteForTranscription(bool signedIn)
    {
        SetupContent();

        using var response = await SendAsync(HttpMethod.Get, signedIn ? Reader : null);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        VerifyNothingRequested();
    }

    [Fact]
    public void EveryTranscriptionRoute_IsAPostThatRequiresSignIn()
    {
        var routes = _app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.Contains("transcribe", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();

        // One for each route template the controller is published under.
        Assert.Equal(4, routes.Length);
        Assert.All(routes, route =>
        {
            Assert.Equal(["POST"], route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods);
            Assert.NotNull(route.Metadata.GetMetadata<IAuthorizeData>());
            Assert.Null(route.Metadata.GetMetadata<IAllowAnonymous>());
        });
    }
    #endregion
}
