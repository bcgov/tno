using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TNO.API.Areas.Services.Models.Content;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Core.Storage;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.AutoClipper;
using TNO.Services.AutoClipper.Audio;
using TNO.Services.AutoClipper.Azure;
using TNO.Services.AutoClipper.Config;
using TNO.Services.AutoClipper.LLM;
using TNO.Services.AutoClipper.Pipeline;
using ApiWorkOrderModel = TNO.API.Areas.Services.Models.WorkOrder.WorkOrderModel;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace TNO.Test.Services.AutoClipper;

/// <summary>
/// AutoClipperManager: for a file synced to S3 only the file downloaded from S3 becomes the source of the clips.
/// When the download returns nothing the work order fails and no process is started.
/// The ffmpeg executable is a stand-in shell script that records each start, so the tests need a POSIX shell and no FFmpeg.
/// </summary>
public sealed class AutoClipperSourceFileTest : IDisposable
{
    #region Variables
    private const string Shell = "/bin/sh";
    private const long ContentId = 42;
    private const long WorkOrderId = 7;
    private readonly string _folder;
    private readonly string _volume;
    private readonly string _s3Path;
    private readonly string _fileAtS3Path;
    #endregion

    #region Constructors
    public AutoClipperSourceFileTest()
    {
        Assert.SkipUnless(File.Exists(Shell), $"The stand-in for ffmpeg is a {Shell} script.");
        _folder = Directory.CreateTempSubdirectory("tno-auto-clipper-source-test-").FullName;
        _volume = Directory.CreateDirectory(Path.Combine(_folder, "volume")).FullName;
        // A relative S3 key, which also names a path under the working directory of the test process.
        _s3Path = $"tno-auto-clipper-source-test-{Guid.NewGuid():N}.mp3";
        _fileAtS3Path = Path.GetFullPath(_s3Path);
    }

    public void Dispose()
    {
        if (File.Exists(_fileAtS3Path)) File.Delete(_fileAtS3Path);
        Directory.Delete(_folder, true);
    }
    #endregion

    #region Tests
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task S3Download_ReturnsNothing_WorkOrderFailsAndNoProcessStarts(bool fileExistsAtS3Path)
    {
        if (fileExistsAtS3Path) File.WriteAllText(_fileAtS3Path, "audio");
        var statuses = new List<WorkOrderStatus>();
        var api = new Mock<IApiService>();
        var http = new HttpClient();
        api.Setup(a => a.OpenClient.Client).Returns(http);
        api.Setup(a => a.FindWorkOrderAsync(WorkOrderId))
            .ReturnsAsync(() => new ApiWorkOrderModel { Id = WorkOrderId, WorkType = WorkOrderType.AutoClip, Status = statuses.Count > 0 ? statuses[^1] : WorkOrderStatus.Submitted, ContentId = ContentId });
        api.Setup(a => a.UpdateWorkOrderAsync(It.IsAny<ApiWorkOrderModel>()))
            .ReturnsAsync((ApiWorkOrderModel workOrder) =>
            {
                statuses.Add(workOrder.Status);
                return workOrder;
            });
        var s3 = new Mock<IS3StorageService>();
        s3.Setup(s => s.DownloadFromS3Async(_s3Path)).ReturnsAsync((Stream?)null);
        var normalizer = new Mock<IAudioNormalizer>();
        var options = new AutoClipperOptions { VolumePath = _volume, FFmpegPath = StandIn() };
        var manager = Manager(api, s3, normalizer, options);
        var content = new ContentModel
        {
            Id = ContentId,
            FileReferences = [new FileReferenceModel { Path = "", IsSyncedToS3 = true, S3Path = _s3Path }],
        };

        await manager.ProcessClipRequestAsync(new ClipRequestModel(WorkOrderId, ContentId, null, ""), content);

        statuses.Should().Equal(WorkOrderStatus.Failed);
        s3.Verify(s => s.DownloadFromS3Async(_s3Path), Times.Once());
        normalizer.Verify(n => n.NormalizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken?>()), Times.Never());
        File.Exists(Path.Combine(_folder, "starts.log")).Should().BeFalse();
        var temp = Path.Combine(_volume, "temp");
        (Directory.Exists(temp) ? Directory.GetFileSystemEntries(temp) : []).Should().BeEmpty("the request's temporary directory is removed when it ends");
    }
    #endregion

    #region Helpers
    private static AutoClipperManager Manager(Mock<IApiService> api, Mock<IS3StorageService> s3, Mock<IAudioNormalizer> normalizer, AutoClipperOptions options)
    {
        var msOptions = MsOptions.Create(options);
        var pipeline = new ClipProcessingPipeline(
            normalizer.Object,
            Mock.Of<IAzureSpeechTranscriptionService>(),
            Mock.Of<IClipSegmentationService>(),
            msOptions,
            NullLogger<ClipProcessingPipeline>.Instance);
        return new AutoClipperManager(
            Mock.Of<IKafkaListener<string, ClipRequestModel>>(),
            pipeline,
            Mock.Of<IStationConfigurationService>(),
            api.Object,
            Mock.Of<IChesService>(),
            MsOptions.Create(new ChesOptions { From = "from@test.com" }),
            msOptions,
            NullLogger<AutoClipperManager>.Instance,
            s3.Object);
    }

    /// <summary>
    /// Write the stand-in for ffmpeg: it records one line per start and exits with 0.
    /// </summary>
    /// <returns>The path of the executable script.</returns>
    private string StandIn()
    {
        var path = Path.Combine(_folder, "ffmpeg-stand-in.sh");
        File.WriteAllText(path, $"""
            #!/bin/sh
            printf 'started\n' >> '{_folder}/starts.log'
            exit 0
            """.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
    #endregion
}
