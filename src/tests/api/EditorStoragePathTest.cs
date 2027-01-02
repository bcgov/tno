using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.API.Middleware;
using TNO.Core.Storage;
using TNO.Core.Storage.Configuration;
using TNO.DAL.Config;
using TNO.DAL.Services;
using TNO.Elastic;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.SignalR;
using TNO.Models.Filters;
using Xunit;
using EditorContentController = TNO.API.Areas.Editor.Controllers.ContentController;
using EditorStorageController = TNO.API.Areas.Editor.Controllers.StorageController;
using EditorWorkOrderController = TNO.API.Areas.Editor.Controllers.WorkOrderController;
using ServicesContentController = TNO.API.Areas.Services.Controllers.ContentController;

namespace TNO.Test.API;

/// <summary>
/// Editor and services endpoints resolve local paths under their storage root and accept only
/// relative paths below a remote (SFTP) location. A refused path answers 400.
/// </summary>
public class EditorStoragePathTest : IDisposable
{
    #region Fixtures
    private const string StorageMessage = "The path must stay within the storage directory.";
    private const string LocationMessage = "The path must stay within the storage location.";

    private readonly string _directory = Directory.CreateTempSubdirectory("tno-editor-storage-test-").FullName;
    private string Root => Path.Combine(_directory, "storage");
    private string LocationRoot => Path.Combine(_directory, "location");

    private readonly Mock<IConnectionHelper> _connection = new();
    private readonly Mock<IFileReferenceService> _fileReferences = new();
    private readonly Mock<IS3StorageService> _s3 = new();

    public EditorStoragePathTest()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LocationRoot);
        File.WriteAllText(Path.Combine(_directory, "outside.mp4"), "outside");
        // Stops a request that has passed the path check at the point it would contact the remote server.
        _connection.Setup(c => c.CreateSftpClient(It.IsAny<Dictionary<string, object>>())).Throws(new RemoteClientRequestedException());
    }

    public void Dispose() => Directory.Delete(_directory, true);

    private sealed class RemoteClientRequestedException : Exception { }

    private string WriteFile(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static Dictionary<string, object> LocationConfiguration(string path) => new()
    {
        ["path"] = JsonDocument.Parse(JsonSerializer.Serialize(path)).RootElement.Clone(),
    };

    private DataLocation RemoteLocation()
    {
        var connection = new Connection("remote", ConnectionType.SSH) { Id = 2 };
        var location = new DataLocation("remote", connection) { Id = 2 };
        _connection.Setup(c => c.GetDataLocation(2)).Returns(location);
        _connection.Setup(c => c.GetConfiguration(connection)).Returns(LocationConfiguration("/remote/media"));
        return location;
    }

    private DataLocation LocalLocation()
    {
        var connection = new Connection("local", ConnectionType.LocalVolume) { Id = 3 };
        var location = new DataLocation("local", connection) { Id = 3 };
        _connection.Setup(c => c.GetDataLocation(3)).Returns(location);
        _connection.Setup(c => c.GetConfiguration(connection)).Returns(LocationConfiguration(LocationRoot));
        return location;
    }

    private IOptions<StorageOptions> UploadStorage() => Options.Create(new StorageOptions { UploadPath = Root });

    private static ClaimsPrincipal Editor() => new(new ClaimsIdentity([new Claim("username", "editor")], "test"));

    private static T SignedIn<T>(T controller) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Editor() } };
        return controller;
    }

    /// <summary>
    /// Run the action behind the API's error handling middleware and return the response status.
    /// </summary>
    private static async Task<HttpStatusCode> StatusAsync(Func<Task> action)
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.EnvironmentName).Returns(Environments.Development);
        var middleware = new ErrorHandlingMiddleware(_ => action(), environment.Object,
            NullLogger<ErrorHandlingMiddleware>.Instance, Options.Create(new JsonOptions()));
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        await middleware.Invoke(context);
        return (HttpStatusCode)context.Response.StatusCode;
    }

    private static Task<HttpStatusCode> StatusAsync(System.Action action) => StatusAsync(() => { action(); return Task.CompletedTask; });

    private Mock<IContentService> ContentWithFile(out Content content)
    {
        content = new Content("uid", "Morning news", "Other source", null, ContentType.AudioVideo, 1, 1) { Id = 7 };
        content.FileReferences.Add(new FileReference(content, "video/mp4", "existing.mp4", "clips/existing.mp4"));
        var contents = new Mock<IContentService>();
        contents.Setup(c => c.FindById(7)).Returns(content);
        return contents;
    }

    private EditorContentController EditorContent(Mock<IContentService> contents, ILogger<EditorContentController>? logger = null)
    {
        var users = new Mock<IUserService>();
        users.Setup(u => u.FindByUsername("editor")).Returns(new User("editor", "editor@example.com") { Id = 1 });
        return SignedIn(new EditorContentController(contents.Object, _fileReferences.Object, Mock.Of<IWorkOrderService>(),
            Mock.Of<IWorkOrderHelper>(), users.Object, Mock.Of<IActionService>(), _connection.Object, Mock.Of<ITopicScoreService>(),
            UploadStorage(), Options.Create(new ElasticOptions()), Mock.Of<IKafkaMessenger>(), Options.Create(new KafkaHubConfig()),
            Options.Create(new JsonSerializerOptions()), logger ?? NullLogger<EditorContentController>.Instance, _s3.Object));
    }

    private EditorStorageController Storage(S3Options? s3 = null) => new(
        _connection.Object, UploadStorage(), Options.Create(new ApiOptions()), _fileReferences.Object,
        NullLogger<EditorStorageController>.Instance, Options.Create(s3 ?? new S3Options()), _s3.Object);

    private static S3Options S3Enabled() => new() { BucketName = "bucket", ServiceUrl = "http://s3", AccessKey = "key", SecretKey = "secret" };

    private static FileReference StoredFile(string path, string contentType = "video/mp4") => new(7, contentType, Path.GetFileName(path), path) { Id = 11 };
    #endregion

    #region Editor content: attach
    [Theory]
    [InlineData("../outside.mp4")]
    [InlineData("clips/../../outside.mp4")]
    public async Task Attach_UploadPathOutsideRoot_IsRefused(string path)
    {
        var controller = EditorContent(ContentWithFile(out _));

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => controller.AttachFileAsync(7, 1, 1, path)));
        _fileReferences.Verify(f => f.Attach(It.IsAny<Content>(), It.IsAny<FileInfo>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        _fileReferences.Verify(f => f.Attach(It.IsAny<ContentFileReference>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Attach_UploadPathUnderRoot_AttachesTheFile()
    {
        var file = WriteFile(Root, "clips/news.mp4", [1]);
        var controller = EditorContent(ContentWithFile(out var content));

        await controller.AttachFileAsync(7, 1, 1, "clips/news.mp4");

        _fileReferences.Verify(f => f.Attach(content, It.Is<FileInfo>(i => i.FullName == file), Root + "/", false), Times.Once);
    }

    [Fact]
    public async Task Attach_LocalLocationPathOutsideRoot_IsRefused()
    {
        LocalLocation();
        var controller = EditorContent(ContentWithFile(out _));

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => controller.AttachFileAsync(7, 3, 1, "../outside.mp4")));
        _fileReferences.Verify(f => f.Attach(It.IsAny<Content>(), It.IsAny<FileInfo>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task Attach_LocalLocationPathUnderRoot_AttachesTheFile()
    {
        LocalLocation();
        var file = WriteFile(LocationRoot, "clips/news.mp4", [1]);
        var controller = EditorContent(ContentWithFile(out var content));

        await controller.AttachFileAsync(7, 3, 1, "clips/news.mp4");

        _fileReferences.Verify(f => f.Attach(content, It.Is<FileInfo>(i => i.FullName == file), LocationRoot, true), Times.Once);
    }

    [Fact]
    public async Task Attach_LocationWithoutPath_AttachesFromTheWorkingDirectory()
    {
        var connection = new Connection("local", ConnectionType.LocalVolume) { Id = 4 };
        _connection.Setup(c => c.GetDataLocation(4)).Returns(new DataLocation("local", connection) { Id = 4 });
        _connection.Setup(c => c.GetConfiguration(connection)).Returns(new Dictionary<string, object>());
        // A location without a path reads relative paths from the working directory, as it always has.
        var folder = "tno-editor-attach-" + Guid.NewGuid().ToString("N");
        var workingFolder = Path.Combine(Directory.GetCurrentDirectory(), folder);
        try
        {
            var file = WriteFile(workingFolder, "news.mp4", [1]);
            var controller = EditorContent(ContentWithFile(out var content));

            Assert.IsType<JsonResult>(await controller.AttachFileAsync(7, 4, 1, $"{folder}/news.mp4"));

            // The service is given the same root the controller checked.
            _fileReferences.Verify(f => f.Attach(content, It.Is<FileInfo>(i => i.FullName == file), ".", true), Times.Once);
        }
        finally
        {
            Directory.Delete(workingFolder, true);
        }
    }
    #endregion

    #region Editor content: upload duration
    [Theory]
    [InlineData("../outside.mp4", typeof(ArgumentException), StorageMessage)]
    [InlineData("clips/news.mp4", typeof(FileNotFoundException), "clips/news.mp4")]
    public async Task UploadedMedia_DurationIsReadOnlyUnderRoot(string storedPath, Type expectedError, string expectedMessage)
    {
        var contents = ContentWithFile(out _);
        _fileReferences.Setup(f => f.UploadAsync(It.IsAny<Content>(), It.IsAny<IFormFile>(), It.IsAny<string>())).ReturnsAsync(StoredFile(storedPath));
        var logger = new Mock<ILogger<EditorContentController>>();
        var controller = EditorContent(contents, logger.Object);
        using var stream = new MemoryStream([1]);

        await controller.UploadFile(7, 1, [new FormFile(stream, 0, 1, "file", "news.mp4")]);

        // A file that does not exist is reported with the path under the root; a path outside it is refused before any read.
        var expected = expectedError == typeof(FileNotFoundException) ? Path.Combine(Root, expectedMessage) : expectedMessage;
        logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.Is<Exception>(e => e.GetType() == expectedError && e.Message.Contains(expected)),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
        _fileReferences.Verify(f => f.UpdateAsync(It.IsAny<FileReference>()), Times.Never);
    }
    #endregion

    #region Editor storage: remote location
    [Theory]
    [InlineData("../media")]
    [InlineData("clips/../../media")]
    public async Task RemoteDirectory_OutsideLocation_IsRefused(string path)
    {
        RemoteLocation();

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => Storage().GetDirectory(2, path)));
        _connection.Verify(c => c.CreateSftpClient(It.IsAny<Dictionary<string, object>>()), Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("clips/today")]
    public void RemoteDirectory_BelowLocation_ContactsTheServer(string path)
    {
        RemoteLocation();
        Assert.Throws<RemoteClientRequestedException>(() => Storage().GetDirectory(2, path));
    }

    [Theory]
    [InlineData("../media")]
    [InlineData("clips/../../media")]
    public async Task RemoteDirectoryExists_OutsideLocation_IsRefused(string path)
    {
        RemoteLocation();

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => Storage().DirectoryExists(2, path)));
        _connection.Verify(c => c.CreateSftpClient(It.IsAny<Dictionary<string, object>>()), Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("clips/today")]
    public void RemoteDirectoryExists_BelowLocation_ContactsTheServer(string path)
    {
        RemoteLocation();
        Assert.Throws<RemoteClientRequestedException>(() => Storage().DirectoryExists(2, path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../news.mp4")]
    [InlineData("clips/../../news.mp4")]
    public async Task RemoteDelete_PathThatIsNotAFileBelowLocation_IsRefused(string path)
    {
        RemoteLocation();

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => Storage().Delete(2, path)));
        _connection.Verify(c => c.CreateSftpClient(It.IsAny<Dictionary<string, object>>()), Times.Never);
    }

    [Fact]
    public void RemoteDelete_FileBelowLocation_ContactsTheServer()
    {
        RemoteLocation();
        Assert.Throws<RemoteClientRequestedException>(() => Storage().Delete(2, "clips/news.mp4"));
    }
    #endregion

    #region Editor storage: S3 upload and media duration
    [Fact]
    public async Task UploadToS3_StoredPathOutsideRoot_IsListedAsFailedAndKept()
    {
        _fileReferences.Setup(f => f.GetFiles(null, null, 100, false)).ReturnsAsync([StoredFile("../outside.mp4")]);

        var result = Assert.IsType<OkObjectResult>(await Storage(S3Enabled()).UploadFileToS3Async());

        Assert.Contains(StorageMessage, JsonSerializer.Serialize(result.Value));
        _s3.Verify(s => s.UploadToS3Async(It.IsAny<string>(), It.IsAny<Stream>()), Times.Never);
        _fileReferences.Verify(f => f.DeleteAndSave(It.IsAny<FileReference>()), Times.Never);
        Assert.True(File.Exists(Path.Combine(_directory, "outside.mp4")));
    }

    [Fact]
    public async Task UploadToS3_StoredPathUnderRoot_UploadsTheFile()
    {
        WriteFile(Root, "clips/news.txt", [1, 2]);
        _fileReferences.Setup(f => f.GetFiles(null, null, 100, false)).ReturnsAsync([StoredFile("clips/news.txt", "text/plain")]);
        _s3.Setup(s => s.UploadToS3Async("clips/news.txt", It.IsAny<Stream>())).ReturnsAsync(true);

        await Storage(S3Enabled()).UploadFileToS3Async();

        _s3.Verify(s => s.UploadToS3Async("clips/news.txt", It.IsAny<Stream>()), Times.Once);
    }

    [Theory]
    [InlineData("../outside.mp4", StorageMessage)]
    [InlineData("clips/news.mp4", "File not found: {root}/clips/news.mp4")]
    public async Task MediaDuration_IsReadOnlyUnderRoot(string storedPath, string expectedMessage)
    {
        _fileReferences.Setup(f => f.GetFiles(null, null, -1, false)).ReturnsAsync([StoredFile(storedPath)]);

        var result = Assert.IsType<OkObjectResult>(await Storage().UpdateMediaDurationAsync());

        var failed = JsonSerializer.Serialize(result.Value);
        Assert.Contains(JsonSerializer.Serialize(expectedMessage.Replace("{root}", Root)).Trim('"'), failed);
        _fileReferences.Verify(f => f.UpdateAsync(It.IsAny<FileReference>()), Times.Never);
    }
    #endregion

    #region Editor work order: remote file request
    private EditorWorkOrderController WorkOrders() => SignedIn(new EditorWorkOrderController(Mock.Of<IWorkOrderService>(), Mock.Of<IUserService>(),
        Mock.Of<IWorkOrderHelper>(), _connection.Object, Mock.Of<IKafkaMessenger>(), Options.Create(new KafkaOptions()),
        Options.Create(new KafkaHubConfig()), Options.Create(new ApiOptions { DataLocation = "local" }), Options.Create(new JsonSerializerOptions())));

    [Theory]
    [InlineData("../news.mp4")]
    [InlineData("clips/../../news.mp4")]
    public async Task RemoteFileRequest_OutsideLocation_IsRefused(string path)
    {
        RemoteLocation();

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => WorkOrders().RequestFileAsync(2, path)));
        _connection.Verify(c => c.CreateSftpClient(It.IsAny<Dictionary<string, object>>()), Times.Never);
    }

    [Fact]
    public async Task RemoteFileRequest_BelowLocation_ContactsTheServer()
    {
        RemoteLocation();
        await Assert.ThrowsAsync<RemoteClientRequestedException>(() => WorkOrders().RequestFileAsync(2, "clips/news.mp4"));
    }
    #endregion

    #region Services content image and content helper
    private ServicesContentController ServicesContent() => new(Mock.Of<IContentService>(), _fileReferences.Object, Mock.Of<IUserService>(),
        Mock.Of<ITagService>(), Mock.Of<IQuoteService>(), Mock.Of<ITopicService>(), Mock.Of<ITopicScoreService>(),
        Mock.Of<IContentAnalysisService>(), Mock.Of<IWorkOrderHelper>(), Mock.Of<IKafkaMessenger>(), Options.Create(new KafkaOptions()),
        Options.Create(new KafkaHubConfig()), UploadStorage(), Options.Create(new JsonSerializerOptions()), NullLogger<ServicesContentController>.Instance);

    [Theory]
    [InlineData("../outside.mp4")]
    [InlineData("images/../../outside.mp4")]
    public async Task ServicesImage_OutsideRoot_IsRefused(string storedPath)
    {
        _fileReferences.Setup(f => f.FindByContentId(7)).Returns([StoredFile(storedPath, "image/png")]);

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => ServicesContent().GetImageFile(7)));
    }

    [Fact]
    public async Task ServicesImage_UnderRoot_IsReturned()
    {
        WriteFile(Root, "images/news.png", [1, 2, 3]);
        _fileReferences.Setup(f => f.FindByContentId(7)).Returns([StoredFile("images/news.png", "image/png")]);

        var result = Assert.IsType<JsonResult>(await ServicesContent().GetImageFile(7));

        Assert.Equal(Convert.ToBase64String([1, 2, 3]), result.Value);
    }

    [Theory]
    [InlineData("../outside.mp4")]
    [InlineData("images/../../outside.mp4")]
    public async Task ContentHelperImage_OutsideRoot_IsRefused(string storedPath)
    {
        _fileReferences.Setup(f => f.FindByContentId(7)).Returns([StoredFile(storedPath, "image/png")]);
        var helper = new ContentHelper(_fileReferences.Object, UploadStorage());

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(() => helper.GetImageAsync(7)));
    }

    [Fact]
    public async Task ContentHelperImage_UnderRoot_IsReturned()
    {
        WriteFile(Root, "images/news.png", [1, 2, 3]);
        _fileReferences.Setup(f => f.FindByContentId(7)).Returns([StoredFile("images/news.png", "image/png")]);

        Assert.Equal(Convert.ToBase64String([1, 2, 3]), await new ContentHelper(_fileReferences.Object, UploadStorage()).GetImageAsync(7));
    }
    #endregion
}
