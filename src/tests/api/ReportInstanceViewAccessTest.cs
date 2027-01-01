using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Reflection;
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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using TNO.API.Areas.Helpers;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.API.Middleware;
using TNO.Ches;
using TNO.Core.Extensions;
using TNO.DAL.Config;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Kafka;
using TNO.Keycloak;
using TNO.TemplateEngine.Models.Reports;
using Xunit;
using ServicesController = TNO.API.Areas.Services.Controllers.ReportInstanceController;
using SubscriberController = TNO.API.Areas.Subscriber.Controllers.ReportInstanceController;

namespace TNO.Test.API;

/// <summary>
/// Viewing a report instance from the subscriber design, sent through the API's own routing, authorization and error handling.
/// A request is answered by the link grant it carries, and otherwise by the rights of the signed-in viewer.
/// The users, reports and link grants are stand-ins, nothing is stored.
/// </summary>
public class ReportInstanceViewAccessTest : IAsyncLifetime
{
    #region Variables
    private const string UserHeader = "X-Test-User";
    private const string RolesHeader = "X-Test-Roles";
    private const string LinkGrantHeader = "X-Link-Grant";
    private const int ReportId = 21;
    private const long InstanceId = 310;
    private const long OtherInstanceId = 311;
    private const long MissingInstanceId = 999;
    private const int LifetimeDays = 3;
    private const string StoredBody = "<p>Stored morning report</p>";
    private const string GeneratedBody = "<p>Generated morning report</p>";

    private static readonly string SubscriberRole = ClientRole.Subscriber.GetName()!;
    private static readonly string AdministratorRole = ClientRole.Administrator.GetName()!;
    private static readonly User Owner = new("owner", "owner@example.com") { Id = 42 };
    private static readonly User Subscribed = new("subscribed", "subscribed@example.com") { Id = 7 };
    private static readonly User Unsubscribed = new("unsubscribed", "unsubscribed@example.com") { Id = 8 };
    private static readonly User Reader = new("reader", "reader@example.com") { Id = 9 };
    private static readonly User Administrator = new("administrator", "administrator@example.com") { Id = 1, Roles = $"[{AdministratorRole}]" };

    private readonly Clock _clock = new();
    private readonly StandInLinkGrants _linkGrants;
    private readonly CollectedLogs _logs = new();
    private readonly Mock<IUserService> _users = new();
    private readonly Mock<IReportInstanceService> _instances = new();
    private readonly Mock<IReportHelper> _reportHelper = new();
    private readonly Report _report;
    private readonly ReportInstance _instance;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    #endregion

    #region Setup
    /// <summary>
    /// The link grant a request carries.
    /// </summary>
    public enum Grant
    {
        /// <summary>A grant for the instance that has not expired.</summary>
        Current,
        /// <summary>No grant.</summary>
        Absent,
        /// <summary>A grant that was issued for a different instance.</summary>
        ForAnotherInstance,
        /// <summary>A grant for the instance that has expired.</summary>
        Expired,
    }

    /// <summary>
    /// Who sends a request.
    /// </summary>
    public enum Viewer
    {
        /// <summary>Nobody is signed in.</summary>
        NotSignedIn,
        /// <summary>The owner of the report instance.</summary>
        Entitled,
        /// <summary>A subscriber with no connection to the report.</summary>
        NotEntitled,
    }

    /// <summary>
    /// A clock the test moves.
    /// </summary>
    private sealed class Clock
    {
        public DateTime Now { get; set; } = new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>
    /// Keeps link grants in memory with the rules of the real service:
    /// a grant is for one instance and stops being valid when it expires.
    /// </summary>
    private sealed class StandInLinkGrants(Clock clock, params long[] instanceIds) : ILinkGrantService
    {
        private readonly ConcurrentDictionary<string, (long InstanceId, DateTime ExpiresOn)> _grants = new();
        private long _lastId;

        /// <summary>The lifetime of each grant that was issued.</summary>
        public ConcurrentQueue<TimeSpan> Lifetimes { get; } = new();

        public IssuedLinkGrant? Create(long instanceId, TimeSpan lifetime)
        {
            if (lifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lifetime));
            if (!instanceIds.Contains(instanceId)) return null;

            this.Lifetimes.Enqueue(lifetime);
            var token = $"grant-{Guid.NewGuid():N}";
            var expiresOn = clock.Now.Add(lifetime);
            _grants[token] = (instanceId, expiresOn);
            return new IssuedLinkGrant(Interlocked.Increment(ref _lastId), token, expiresOn);
        }

        public bool IsValid(string? token, long instanceId)
        {
            return token != null && _grants.TryGetValue(token, out var grant) && grant.InstanceId == instanceId && clock.Now < grant.ExpiresOn;
        }

        public bool Revoke(long id) => throw new NotSupportedException();
    }

    /// <summary>
    /// Keeps everything the application writes to its log, at every level.
    /// </summary>
    private sealed class CollectedLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Collector(this.Entries);

        public void Dispose() { }

        private sealed class Collector(ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                entries.Enqueue($"{state}");
                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue($"{formatter(state, exception)} {exception}");
            }
        }
    }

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
    /// Limits the application to the two report instance controllers under test.
    /// </summary>
    private sealed class ReportInstanceControllersOnly : ControllerFeatureProvider
    {
        protected override bool IsController(TypeInfo typeInfo) => typeInfo.AsType() == typeof(SubscriberController) || typeInfo.AsType() == typeof(ServicesController);
    }

    /// <summary>
    /// Hands over the API's host when it has been built, and stops the API from going on to run it.
    /// Only the thread that starts the API is listened to, so hosts built by other tests are left alone.
    /// </summary>
    private sealed class BuiltHostObserver(Thread thread, Action<IHost> built) : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly List<IDisposable> _subscriptions = [];

        public void OnNext(DiagnosticListener value)
        {
            if (Thread.CurrentThread == thread && value.Name == "Microsoft.Extensions.Hosting") _subscriptions.Add(value.Subscribe(this));
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (Thread.CurrentThread != thread || value.Key != "HostBuilt") return;

            built((IHost)value.Value!);
            throw new HostAbortedException();
        }

        public void OnCompleted() { }

        public void OnError(Exception error) { }

        public void Dispose() => _subscriptions.ForEach(subscription => subscription.Dispose());
    }

    /// <summary>
    /// Creates a new instance of a ReportInstanceViewAccessTest object, with a private report that has a stored body.
    /// </summary>
    public ReportInstanceViewAccessTest()
    {
        _linkGrants = new StandInLinkGrants(_clock, InstanceId, OtherInstanceId);

        _report = new Report(ReportId, "Morning report", 1, Owner.Id);
        _report.SubscribersManyToMany.Add(new UserReport(Subscribed.Id, ReportId));
        _report.SubscribersManyToMany.Add(new UserReport(Unsubscribed.Id, ReportId, isSubscribed: false));
        _instance = new ReportInstance(InstanceId, ReportId, Owner.Id) { Report = _report, Subject = "Morning report", Body = StoredBody };

        foreach (var user in new[] { Owner, Subscribed, Unsubscribed, Reader, Administrator })
            _users.Setup(x => x.FindByUsername(user.Username)).Returns(user);
        _instances.Setup(x => x.FindById(InstanceId)).Returns(_instance);
        _reportHelper.Setup(x => x.PreviewReportInstanceAsync(It.IsAny<TNO.API.Areas.Services.Models.ReportInstance.ReportInstanceModel>(), It.IsAny<int>(), It.IsAny<bool>()))
            .ReturnsAsync(new ReportResultModel { ReportId = ReportId, InstanceId = InstanceId, Subject = "Morning report", Body = GeneratedBody });
    }

    /// <summary>
    /// Start the API pipeline (error handling, routing, request logging, authentication, authorization, controllers) on a free local port.
    /// </summary>
    /// <returns></returns>
    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddTransient(s => s.GetRequiredService<IHttpContextAccessor>().HttpContext?.User ?? new ClaimsPrincipal());
        builder.Services.AddControllers().ConfigureApplicationPartManager(manager =>
        {
            manager.ApplicationParts.Clear();
            manager.ApplicationParts.Add(new AssemblyPart(typeof(SubscriberController).Assembly));
            foreach (var provider in manager.FeatureProviders.OfType<ControllerFeatureProvider>().ToArray())
                manager.FeatureProviders.Remove(provider);
            manager.FeatureProviders.Add(new ReportInstanceControllersOnly());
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
        builder.Services.AddScoped<WatchSubscriptionChange>();
        builder.Services.AddSingleton<ILinkGrantService>(_linkGrants);
        builder.Services.AddSingleton(_users.Object);
        builder.Services.AddSingleton(_instances.Object);
        builder.Services.AddSingleton(_reportHelper.Object);
        builder.Services.AddSingleton(Mock.Of<IReportService>());
        builder.Services.AddSingleton(Mock.Of<IProductService>());
        builder.Services.AddSingleton(Mock.Of<INotificationService>());
        builder.Services.AddSingleton(Mock.Of<IChesService>());
        builder.Services.AddSingleton(Mock.Of<IKafkaMessenger>());
        builder.Services.AddSingleton(Options.Create(new KafkaOptions()));
        builder.Services.AddSingleton(Options.Create(new KafkaHubConfig()));
        builder.Services.AddSingleton(Options.Create(new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        builder.Services.AddSingleton(Options.Create(new LinkGrantOptions { LifetimeDays = LifetimeDays }));

        _app = builder.Build();
        _app.UseMiddleware<ErrorHandlingMiddleware>();
        _app.UseRouting();
        _app.UseMiddleware<LogRequestMiddleware>();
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
    /// Issue a grant of the specified kind and return its token, or null for a request that carries none.
    /// </summary>
    private string? Issue(Grant grant)
    {
        var lifetime = TimeSpan.FromDays(LifetimeDays);
        switch (grant)
        {
            case Grant.Current:
                return _linkGrants.Create(InstanceId, lifetime)!.Token;
            case Grant.ForAnotherInstance:
                return _linkGrants.Create(OtherInstanceId, lifetime)!.Token;
            case Grant.Expired:
                var token = _linkGrants.Create(InstanceId, lifetime)!.Token;
                _clock.Now = _clock.Now.Add(lifetime);
                return token;
            default:
                return null;
        }
    }

    private static User? UserFor(Viewer viewer) => viewer switch
    {
        Viewer.Entitled => Owner,
        Viewer.NotEntitled => Reader,
        _ => null,
    };

    private static void SignIn(HttpRequestMessage request, User? user, string? roles = null)
    {
        if (user == null) return;
        request.Headers.Add(UserHeader, user.Username);
        request.Headers.Add(RolesHeader, roles ?? SubscriberRole);
    }

    /// <summary>
    /// Ask to view a report instance, as the report page does.
    /// </summary>
    private Task<HttpResponseMessage> ViewAsync(string? grant = null, User? user = null, long instanceId = InstanceId, string query = "?regenerate=false")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/subscriber/report/instances/{instanceId}/view{query}");
        if (grant != null) request.Headers.Add(LinkGrantHeader, grant);
        SignIn(request, user);
        return _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Ask for a link grant, as the reporting service does before it sends a report.
    /// </summary>
    private Task<HttpResponseMessage> AddLinkGrantAsync(long instanceId = InstanceId, User? user = null, string? roles = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/services/report/instances/{instanceId}/link-grants");
        SignIn(request, user, roles);
        return _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return body.RootElement.Clone();
    }

    private static async Task AssertReportAsync(HttpResponseMessage response, string expectedBody)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await ReadJsonAsync(response);
        Assert.Equal(InstanceId, report.GetProperty("instanceId").GetInt64());
        Assert.Equal(expectedBody, report.GetProperty("body").GetString());
    }

    private void VerifyNothingGenerated()
    {
        _reportHelper.Verify(x => x.PreviewReportInstanceAsync(It.IsAny<TNO.API.Areas.Services.Models.ReportInstance.ReportInstanceModel>(), It.IsAny<int>(), It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// Run the API's own startup with the specified settings, up to the point where it has built its host,
    /// and return that host without starting it.
    /// </summary>
    private static IHost BuildApiHost(params string[] settings)
    {
        var entryPoint = typeof(SubscriberController).Assembly.EntryPoint!;
        // The database is named so that the startup can register it; nothing connects to it.
        string[] args = [$"--contentRoot={AppContext.BaseDirectory}", "--environment=Production", "--ConnectionStrings:TNO=Host=localhost;Database=not-used", .. settings];
        IHost? host = null;
        Exception? failure = null;
        var startup = new Thread(() =>
        {
            using var observer = new BuiltHostObserver(Thread.CurrentThread, built => host = built);
            using var subscription = DiagnosticListener.AllListeners.Subscribe(observer);
            try
            {
                entryPoint.Invoke(null, [args]);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is HostAbortedException)
            {
                // The host was handed over.
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        { IsBackground = true };
        startup.Start();

        Assert.True(startup.Join(TimeSpan.FromMinutes(2)), "The API did not build its host.");
        Assert.Null(failure);
        return Assert.IsAssignableFrom<IHost>(host);
    }

    /// <summary>
    /// Check the settings the way the host does when it starts, before anything else runs.
    /// </summary>
    private static void ValidateStartup(IHost host) => host.Services.GetRequiredService<IStartupValidator>().Validate();
    #endregion

    #region Tests
    [Theory]
    [InlineData(Grant.Current, Viewer.NotSignedIn, HttpStatusCode.OK)]
    [InlineData(Grant.Current, Viewer.Entitled, HttpStatusCode.OK)]
    [InlineData(Grant.Current, Viewer.NotEntitled, HttpStatusCode.OK)]
    [InlineData(Grant.Absent, Viewer.NotSignedIn, HttpStatusCode.Unauthorized)]
    [InlineData(Grant.Absent, Viewer.Entitled, HttpStatusCode.OK)]
    [InlineData(Grant.Absent, Viewer.NotEntitled, HttpStatusCode.Forbidden)]
    [InlineData(Grant.ForAnotherInstance, Viewer.NotSignedIn, HttpStatusCode.Unauthorized)]
    [InlineData(Grant.ForAnotherInstance, Viewer.Entitled, HttpStatusCode.OK)]
    [InlineData(Grant.ForAnotherInstance, Viewer.NotEntitled, HttpStatusCode.Forbidden)]
    [InlineData(Grant.Expired, Viewer.NotSignedIn, HttpStatusCode.Unauthorized)]
    [InlineData(Grant.Expired, Viewer.Entitled, HttpStatusCode.OK)]
    [InlineData(Grant.Expired, Viewer.NotEntitled, HttpStatusCode.Forbidden)]
    public async Task View_IsAnsweredByTheGrantThenByTheViewersRights(Grant grant, Viewer viewer, HttpStatusCode expected)
    {
        using var response = await ViewAsync(Issue(grant), UserFor(viewer));

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.OK) await AssertReportAsync(response, StoredBody);
        VerifyNothingGenerated();
    }

    [Theory]
    [InlineData(Viewer.NotSignedIn)]
    [InlineData(Viewer.Entitled)]
    [InlineData(Viewer.NotEntitled)]
    public async Task ViewByGrant_ReturnsTheStoredReportAndIsNotToBeStored(Viewer viewer)
    {
        using var response = await ViewAsync(Issue(Grant.Current), UserFor(viewer));

        await AssertReportAsync(response, StoredBody);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task ViewByTheViewersOwnRights_DoesNotSetNoStore()
    {
        using var response = await ViewAsync(user: Owner);

        await AssertReportAsync(response, StoredBody);
        Assert.Null(response.Headers.CacheControl);
    }

    [Fact]
    public async Task Subscriber_SeesTheReport()
    {
        using var response = await ViewAsync(user: Subscribed);

        await AssertReportAsync(response, StoredBody);
    }

    [Fact]
    public async Task ViewerWhoUnsubscribed_IsForbidden()
    {
        using var response = await ViewAsync(user: Unsubscribed);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PublicReport_IsShownToAnySignedInViewer()
    {
        _report.IsPublic = true;

        using var response = await ViewAsync(user: Reader);

        await AssertReportAsync(response, StoredBody);
    }

    [Fact]
    public async Task PublicReport_IsNotShownWithoutSigningIn()
    {
        _report.IsPublic = true;

        using var response = await ViewAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Administrator_SeesAnyInstance()
    {
        using var response = await ViewAsync(user: Administrator);

        await AssertReportAsync(response, StoredBody);
    }

    [Fact]
    public async Task Administrator_MayRegenerateAnyInstance()
    {
        using var response = await ViewAsync(user: Administrator, query: "?regenerate=true");

        await AssertReportAsync(response, GeneratedBody);
        _reportHelper.Verify(x => x.PreviewReportInstanceAsync(It.IsAny<TNO.API.Areas.Services.Models.ReportInstance.ReportInstanceModel>(), Administrator.Id, It.IsAny<bool>()), Times.Once);
    }

    [Fact]
    public async Task AdministratorActingAsAnotherUser_HasThatUsersRights()
    {
        var acting = new User("acting", "acting@example.com") { Id = 2, Roles = $"[{AdministratorRole}]", Preferences = JsonDocument.Parse($$"""{ "impersonate": "{{Reader.Key}}" }""") };
        _users.Setup(x => x.FindByUsername(acting.Username)).Returns(acting);
        _users.Setup(x => x.FindByUserKey(Reader.Key)).Returns(Reader);

        using var response = await ViewAsync(user: acting);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SignedInWithoutAnAccount_IsForbidden()
    {
        using var response = await ViewAsync(user: new User("visitor", "visitor@example.com"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// A grant shows the stored report only. A request that needs the report to be generated
    /// (asked for, nothing stored yet, or a collection-only report) is left to the viewer's own rights.
    /// </summary>
    [Theory]
    [InlineData("regenerate", Viewer.NotSignedIn, HttpStatusCode.Unauthorized)]
    [InlineData("regenerate", Viewer.NotEntitled, HttpStatusCode.Forbidden)]
    [InlineData("empty body", Viewer.NotSignedIn, HttpStatusCode.Unauthorized)]
    [InlineData("empty body", Viewer.NotEntitled, HttpStatusCode.Forbidden)]
    [InlineData("collection only", Viewer.NotSignedIn, HttpStatusCode.Unauthorized)]
    [InlineData("collection only", Viewer.NotEntitled, HttpStatusCode.Forbidden)]
    public async Task Grant_DoesNotGenerateTheReport(string situation, Viewer viewer, HttpStatusCode expected)
    {
        if (situation == "empty body") _instance.Body = "";
        if (situation == "collection only") _report.Settings = JsonDocument.Parse("""{ "collectionOnly": true }""");
        var query = situation == "regenerate" ? "?regenerate=true" : "?regenerate=false";

        using var response = await ViewAsync(Issue(Grant.Current), UserFor(viewer), query: query);

        Assert.Equal(expected, response.StatusCode);
        VerifyNothingGenerated();
    }

    [Fact]
    public async Task EntitledViewerCarryingAGrant_RegeneratesByTheirOwnRights()
    {
        using var response = await ViewAsync(Issue(Grant.Current), Owner, query: "?regenerate=true");

        await AssertReportAsync(response, GeneratedBody);
        Assert.Null(response.Headers.CacheControl);
        _reportHelper.Verify(x => x.PreviewReportInstanceAsync(It.IsAny<TNO.API.Areas.Services.Models.ReportInstance.ReportInstanceModel>(), Owner.Id, It.IsAny<bool>()), Times.Once);
    }

    [Theory]
    [InlineData(Grant.Absent)]
    [InlineData(Grant.ForAnotherInstance)]
    public async Task MissingInstance_IsUnauthorizedWithoutSigningIn(Grant grant)
    {
        using var response = await ViewAsync(Issue(grant), instanceId: MissingInstanceId);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MissingInstance_IsNoContentForASignedInViewer()
    {
        using var response = await ViewAsync(user: Reader, instanceId: MissingInstanceId);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData("g")]
    [InlineData("X-Link-Grant")]
    [InlineData("linkGrant")]
    public async Task Grant_IsReadFromTheHeaderOnly(string queryName)
    {
        var token = Issue(Grant.Current);

        using var response = await ViewAsync(query: $"?regenerate=false&{queryName}={token}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GrantValue_IsNotWrittenToTheLog()
    {
        var current = Issue(Grant.Current)!;
        var other = Issue(Grant.ForAnotherInstance)!;

        using var granted = await ViewAsync(current);
        using var refused = await ViewAsync(other);
        using var forbidden = await ViewAsync(other, Reader);

        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.NotEmpty(_logs.Entries);
        Assert.DoesNotContain(_logs.Entries, entry => entry.Contains(current) || entry.Contains(other));
    }

    [Fact]
    public async Task LinkGrant_IsIssuedForTheConfiguredLifetime()
    {
        using var response = await AddLinkGrantAsync(user: Administrator, roles: AdministratorRole);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var grant = await ReadJsonAsync(response);
        Assert.Equal(["expiresOn", "token"], grant.EnumerateObject().Select(p => p.Name).Order());
        Assert.False(String.IsNullOrWhiteSpace(grant.GetProperty("token").GetString()));
        Assert.Equal(_clock.Now.AddDays(LifetimeDays), grant.GetProperty("expiresOn").GetDateTimeOffset().UtcDateTime);
        Assert.Equal([TimeSpan.FromDays(LifetimeDays)], _linkGrants.Lifetimes);
    }

    [Fact]
    public async Task IssuedLinkGrant_OpensItsInstanceWithoutSigningIn()
    {
        using var issued = await AddLinkGrantAsync(user: Administrator, roles: AdministratorRole);
        var token = (await ReadJsonAsync(issued)).GetProperty("token").GetString();

        using var response = await ViewAsync(token);

        await AssertReportAsync(response, StoredBody);
    }

    [Fact]
    public async Task LinkGrant_ForAMissingInstance_IsNoContent()
    {
        using var response = await AddLinkGrantAsync(MissingInstanceId, Administrator, AdministratorRole);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(_linkGrants.Lifetimes);
    }

    [Fact]
    public async Task LinkGrant_IsNotIssuedWithoutTheServiceRole()
    {
        using var notSignedIn = await AddLinkGrantAsync();
        using var subscriber = await AddLinkGrantAsync(user: Owner, roles: SubscriberRole);

        Assert.Equal(HttpStatusCode.Unauthorized, notSignedIn.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, subscriber.StatusCode);
        Assert.Empty(_linkGrants.Lifetimes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(-1)]
    public void Startup_RefusesALifetimeOutsideOneToThirtyDays(int days)
    {
        using var host = BuildApiHost($"--LinkGrant:LifetimeDays={days}");

        var error = Assert.Throws<OptionsValidationException>(() => ValidateStartup(host));
        Assert.Equal(["LinkGrant LifetimeDays must be from 1 to 30."], error.Failures);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void Startup_AcceptsALifetimeFromOneToThirtyDays(int days)
    {
        using var host = BuildApiHost($"--LinkGrant:LifetimeDays={days}");

        ValidateStartup(host);
        Assert.Equal(days, host.Services.GetRequiredService<IOptions<LinkGrantOptions>>().Value.LifetimeDays);
    }

    [Fact]
    public void Startup_UsesTheLifetimeInTheSettingsFile()
    {
        using var host = BuildApiHost();

        ValidateStartup(host);
        Assert.Equal(7, host.Services.GetRequiredService<IOptions<LinkGrantOptions>>().Value.LifetimeDays);
    }
    #endregion
}
