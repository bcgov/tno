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
using TNO.Core.Storage;
using TNO.DAL.Config;
using TNO.DAL.Services;
using TNO.Elastic;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.SignalR;
using TNO.Keycloak;
using Xunit;

namespace TNO.Test.API;

/// <summary>
/// The subscriber content endpoints that read files by path, and adding content, sent through the API's own routing, authorization and error handling.
/// Files are read from a temporary upload directory; the user, content and S3 services are stand-ins, nothing is stored or published.
/// </summary>
public class SubscriberContentPathTest : IAsyncLifetime
{
    #region Variables
    private const string ContentsPath = "/api/subscriber/contents";
    private const string UserHeader = "X-Test-User";
    private const string RolesHeader = "X-Test-Roles";
    private const string ImagePath = "Daily_News/front-page.jpg";
    private const string AudioPath = "Radio/interview.mp3";

    private static readonly string SubscriberRole = ClientRole.Subscriber.GetName()!;
    private static readonly User Reader = new("reader", "reader@example.com") { Id = 7 };
    private static readonly byte[] ImageBytes = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];
    private static readonly byte[] AudioBytes = [0x49, 0x44, 0x33, 5, 6, 7, 8];
    private static readonly byte[] OutsideBytes = [9, 9, 9, 9];

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"subscriber-content-{Guid.NewGuid():N}");
    private readonly Mock<IContentService> _contents = new();
    private readonly Mock<IS3StorageService> _s3 = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    /// <summary>
    /// get - The upload directory the API reads files from.
    /// </summary>
    private string UploadPath => Path.Combine(_directory, "uploads");

    /// <summary>
    /// get - A directory beside the upload directory, which the API does not read from.
    /// </summary>
    private string OutsidePath => Path.Combine(_directory, "outside");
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
    /// Create the upload directory with an image and an audio file, a second copy of each beside it,
    /// and start the API pipeline (error handling, routing, authentication, authorization, controllers) on a free local port.
    /// </summary>
    /// <returns></returns>
    public async ValueTask InitializeAsync()
    {
        WriteFile(UploadPath, ImagePath, ImageBytes);
        WriteFile(UploadPath, AudioPath, AudioBytes);
        WriteFile(UploadPath, "Daily_News/notes.txt", [1]);
        Directory.CreateDirectory(Path.Combine(UploadPath, "Daily_News", "archive.jpg"));
        WriteFile(OutsidePath, "front-page.jpg", OutsideBytes);
        WriteFile(OutsidePath, "interview.mp3", OutsideBytes);

        var users = new Mock<IUserService>();
        users.Setup(x => x.FindByUsername(Reader.Username)).Returns(Reader);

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
        builder.Services.AddSingleton(_s3.Object);
        builder.Services.AddSingleton(Mock.Of<IFileReferenceService>());
        builder.Services.AddSingleton(Mock.Of<INotificationService>());
        builder.Services.AddSingleton(Mock.Of<IKafkaMessenger>());
        builder.Services.AddSingleton(Options.Create(new KafkaHubConfig()));
        builder.Services.AddSingleton(Options.Create(new ElasticOptions()));
        builder.Services.AddSingleton(Options.Create(new KafkaOptions()));
        builder.Services.AddSingleton(Options.Create(new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        builder.Services.AddSingleton(Options.Create(new StorageOptions
        {
            UploadPath = UploadPath,
            AllowAnonymousDownloadFileTypes = ["png", "jpg"],
        }));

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
    /// Stop the API pipeline and remove the temporary directory.
    /// </summary>
    /// <returns></returns>
    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
    #endregion

    #region Helpers
    private static void WriteFile(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, User? user = null, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (user != null)
        {
            request.Headers.Add(UserHeader, user.Username);
            request.Headers.Add(RolesHeader, SubscriberRole);
        }
        return _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Request a file without signing in, as an image in an email is requested.
    /// </summary>
    private Task<HttpResponseMessage> DownloadAsync(string path)
        => SendAsync(HttpMethod.Get, $"{ContentsPath}/download?path={Uri.EscapeDataString(path)}");

    private Task<HttpResponseMessage> StreamAsync(string path, User? user)
        => SendAsync(HttpMethod.Get, $"{ContentsPath}/stream?path={Uri.EscapeDataString(path)}", user);

    private Task<HttpResponseMessage> AddAsync(JsonObject content, User? user)
        => SendAsync(HttpMethod.Post, ContentsPath, user, JsonContent.Create(content));

    /// <summary>
    /// The content the subscriber design sends when a user adds their own story to a report.
    /// </summary>
    private static JsonObject NewContent() => new()
    {
        ["id"] = 0,
        ["status"] = "Published",
        ["contentType"] = "Internet",
        ["uid"] = "",
        ["sourceUrl"] = "",
        ["licenseId"] = 1,
        ["mediaTypeId"] = 1,
        ["otherSource"] = "Manual source",
        ["headline"] = "My private article",
        ["byline"] = "",
        ["summary"] = "",
        ["body"] = "<p>My story.</p>",
        ["isHidden"] = false,
        ["isApproved"] = true,
        ["isPrivate"] = true,
        ["actions"] = new JsonArray(),
        ["tags"] = new JsonArray(),
        ["labels"] = new JsonArray(),
        ["topics"] = new JsonArray(),
        ["tonePools"] = new JsonArray(),
        ["quotes"] = new JsonArray(),
        ["versions"] = new JsonObject(),
    };

    /// <summary>
    /// Save content as the content service does, by giving it an identifier.
    /// </summary>
    private void SetupSave()
    {
        _contents.Setup(x => x.AddAndSave(It.IsAny<Content>())).Returns((Content content) => { content.Id = 99; return content; });
    }

    private Task<byte[]> ReadBytesAsync(HttpResponseMessage response)
        => response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);

    private void VerifyS3NotRead()
    {
        _s3.Verify(x => x.DownloadFromS3Async(It.IsAny<string>()), Times.Never);
    }
    #endregion

    #region Download
    [Theory]
    [InlineData(ImagePath)]
    [InlineData("/" + ImagePath)]
    public async Task Download_AllowedImageUnderTheRoot_IsReturned(string path)
    {
        using var response = await DownloadAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ImageBytes, await ReadBytesAsync(response));
    }

    [Fact]
    public async Task Download_PathOutsideTheRoot_IsNotFound()
    {
        // The file exists and is an allowed type, it is only its location that is not served.
        Assert.True(File.Exists(Path.Combine(UploadPath, "..", "outside", "front-page.jpg")));

        using var response = await DownloadAsync("../outside/front-page.jpg");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(OutsideBytes, await ReadBytesAsync(response));
    }

    [Fact]
    public async Task Download_LinkUnderTheRoot_IsNotFound()
    {
        var link = Path.Combine(UploadPath, "Daily_News", "linked.jpg");
        try
        {
            File.CreateSymbolicLink(link, Path.Combine(OutsidePath, "front-page.jpg"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Links cannot be created on this machine.");
        }

        using var response = await DownloadAsync("Daily_News/linked.jpg");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Download_FileTypeThatIsNotAllowed_IsNotFound()
    {
        using var response = await DownloadAsync("Daily_News/notes.txt");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("Daily_News/missing.jpg")]
    [InlineData("Daily_News/archive.jpg")]
    public async Task Download_PathThatIsNotAFile_IsNotFound(string path)
    {
        using var response = await DownloadAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
    #endregion

    #region Stream
    [Fact]
    public async Task Stream_FileUnderTheRoot_IsReturned()
    {
        using var response = await StreamAsync(AudioPath, Reader);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("audio/mpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(AudioBytes, await ReadBytesAsync(response));
    }

    [Fact]
    public async Task Stream_FileInS3_IsReturnedFromS3()
    {
        byte[] stored = [4, 3, 2, 1];
        _s3.Setup(x => x.DownloadFromS3Async(AudioPath)).ReturnsAsync(() => new MemoryStream(stored));

        using var response = await StreamAsync(AudioPath, Reader);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(stored, await ReadBytesAsync(response));
    }

    [Fact]
    public async Task Stream_PathOutsideTheRoot_IsNotFound()
    {
        Assert.True(File.Exists(Path.Combine(UploadPath, "..", "outside", "interview.mp3")));

        using var response = await StreamAsync("../outside/interview.mp3", Reader);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(OutsideBytes, await ReadBytesAsync(response));
        VerifyS3NotRead();
    }

    [Fact]
    public async Task Stream_MissingFile_IsBadRequest()
    {
        using var response = await StreamAsync("Radio/missing.mp3", Reader);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Stream_NotSignedIn_IsUnauthorized()
    {
        using var response = await StreamAsync(AudioPath, null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        VerifyS3NotRead();
    }
    #endregion

    #region Add
    [Fact]
    public async Task Add_WithAFileReference_IsBadRequest()
    {
        SetupSave();
        var content = NewContent();
        content["fileReferences"] = new JsonArray(new JsonObject
        {
            ["contentType"] = "image/jpeg",
            ["fileName"] = "front-page.jpg",
            ["path"] = ImagePath,
        });

        using var response = await AddAsync(content, Reader);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _contents.Verify(x => x.AddAndSave(It.IsAny<Content>()), Times.Never);
        _contents.Verify(x => x.RequestIndex(It.IsAny<Content>(), It.IsAny<IndexRequestAction?>(), It.IsAny<int?>(), It.IsAny<string>()), Times.Never);
    }

    /// <summary>
    /// The subscriber design sends an empty array; a request without the property is the same.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Add_WithNoFileReferences_IsCreatedForTheCaller(bool sendEmptyArray)
    {
        SetupSave();
        var content = NewContent();
        if (sendEmptyArray) content["fileReferences"] = new JsonArray();

        using var response = await AddAsync(content, Reader);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(99, body.RootElement.GetProperty("id").GetInt64());
        Assert.Equal(Reader.Id, body.RootElement.GetProperty("ownerId").GetInt32());
        Assert.Equal(0, body.RootElement.GetProperty("fileReferences").GetArrayLength());
        _contents.Verify(x => x.AddAndSave(It.Is<Content>(c =>
            c.OwnerId == Reader.Id && c.Headline == "My private article" && c.IsPrivate && c.FileReferences.Count == 0)), Times.Once);
    }
    #endregion
}
