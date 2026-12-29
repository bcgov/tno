using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TNO.API.Areas.Services.Models.Content;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.FFmpeg;
using TNO.Services.FFmpeg.Config;
using MsOptions = Microsoft.Extensions.Options.Options;
using WorkOrderModel = TNO.API.Areas.Services.Models.WorkOrder.WorkOrderModel;

namespace TNO.Test.Services.FFmpeg;

/// <summary>
/// FFmpegManager: a stored file reference is resolved under the volume and converted by starting the ffmpeg executable
/// directly with its argument list. The executable is a script that records the arguments it receives, so FFmpeg is not needed.
/// </summary>
public sealed class FFmpegConversionTest : IDisposable
{
    #region Variables
    private const string Shell = "/bin/sh";
    private const int MediaTypeId = 4;
    private const long ContentId = 42;
    private readonly string _folder;
    private readonly string _volume;
    private readonly string _argumentsFile;
    #endregion

    #region Classes
    private sealed class Manager(Harness harness) : FFmpegManager(
        harness.Listener.Object,
        harness.Api.Object,
        harness.Ches.Object,
        MsOptions.Create(new ChesOptions { From = "from@test.com" }),
        MsOptions.Create(harness.Options),
        NullLogger<FFmpegManager>.Instance)
    {
        public Task Handle(ConsumeResult<string, IndexRequestModel> result) => HandleMessageAsync(result);
    }

    private sealed class Harness : IDisposable
    {
        private readonly HttpClient _http = new();

        public Mock<IApiService> Api { get; } = new();
        public Mock<IKafkaListener<string, IndexRequestModel>> Listener { get; } = new();
        public Mock<IChesService> Ches { get; } = new();
        public FFmpegOptions Options { get; }
        public ContentModel Content { get; }
        public List<WorkOrderModel> AddedWorkOrders { get; } = [];
        public List<string> UpdatedPaths { get; } = [];
        public Manager Manager { get; }

        public Harness(string volume, string executable, string storedPath)
        {
            this.Options = new FFmpegOptions
            {
                VolumePath = volume,
                FFmpegPath = executable,
                // The update loop runs once.
                RetryUpdateLimit = 0,
                Converters = [new ConverterOptions { MediaTypeId = MediaTypeId, FromFormat = ".mov", ToFormat = ".mp3" }],
            };
            this.Content = new ContentModel
            {
                Id = ContentId,
                MediaTypeId = MediaTypeId,
                FileReferences = [new FileReferenceModel { ContentId = ContentId, Path = storedPath, FileName = Path.GetFileName(storedPath) }],
            };
            this.Api.Setup(a => a.OpenClient.Client).Returns(_http);
            this.Api.Setup(a => a.FindContentByIdAsync(ContentId, It.IsAny<bool>())).ReturnsAsync(() => this.Content);
            // The API returns the work orders added so far.
            this.Api.Setup(a => a.FindWorkOrderForContentIdAsync(ContentId)).ReturnsAsync(() => this.AddedWorkOrders.ToArray());
            this.Api.Setup(a => a.AddWorkOrderAsync(It.IsAny<WorkOrderModel>()))
                .ReturnsAsync((WorkOrderModel workOrder) =>
                {
                    this.AddedWorkOrders.Add(workOrder);
                    workOrder.Id = this.AddedWorkOrders.Count;
                    return workOrder;
                });
            this.Api.Setup(a => a.UpdateWorkOrderAsync(It.IsAny<WorkOrderModel>())).ReturnsAsync((WorkOrderModel workOrder) => workOrder);
            this.Api.Setup(a => a.UpdateFileAsync(It.IsAny<ContentModel>(), It.IsAny<bool>(), It.IsAny<int?>()))
                .ReturnsAsync((ContentModel content, bool _, int? _) =>
                {
                    this.UpdatedPaths.Add(content.FileReferences.First().Path);
                    return content;
                });
            this.Manager = new Manager(this);
        }

        public static ConsumeResult<string, IndexRequestModel> Message() => new()
        {
            Message = new Message<string, IndexRequestModel> { Key = $"{ContentId}", Value = new IndexRequestModel(ContentId) },
        };

        public void Dispose() => _http.Dispose();
    }
    #endregion

    #region Constructors
    public FFmpegConversionTest()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in for ffmpeg is a shell script.");
        Assert.SkipUnless(File.Exists(Shell), $"The stand-in for ffmpeg runs with {Shell}.");
        _folder = Directory.CreateTempSubdirectory("tno-ffmpeg-test-").FullName;
        _volume = Directory.CreateDirectory(Path.Combine(_folder, "volume")).FullName;
        _argumentsFile = Path.Combine(_folder, "arguments");
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }
    #endregion

    #region Tests
    [Fact]
    public async Task MovReference_StartsOneProcessWithConvertArguments()
    {
        var source = CreateFile(Path.Combine(_volume, "2026", "12", "29", "morning news.mov"));
        var output = Path.Combine(_volume, "2026", "12", "29", "morning news.mp3");
        using var harness = new Harness(_volume, StandIn(0), "/2026/12/29/morning news.mov");

        await harness.Manager.Handle(Harness.Message());

        var runs = RecordedRuns();
        var arguments = Assert.Single(runs);
        Assert.Equal(new[] { "-nostdin", "-protocol_whitelist", "file", "-i", source, "-y", output }, arguments);
        Assert.Equal(new[] { "/2026/12/29/morning news.mp3" }, harness.UpdatedPaths);
        var workOrder = Assert.Single(harness.AddedWorkOrders);
        Assert.Equal(WorkOrderStatus.Completed, workOrder.Status);
        harness.Listener.Verify(l => l.Commit(It.IsAny<ConsumeResult<string, IndexRequestModel>>()), Times.Once);
    }

    [Fact]
    public async Task OutsideRoot_IsRefused()
    {
        // The file exists, so only its place outside the volume keeps it from being converted.
        CreateFile(Path.Combine(_folder, "outside.mov"));
        using var harness = new Harness(_volume, StandIn(0), "../outside.mov");

        await harness.Manager.Handle(Harness.Message());

        Assert.Empty(RecordedRuns());
        var workOrder = Assert.Single(harness.AddedWorkOrders);
        Assert.Equal(WorkOrderType.FFmpeg, workOrder.WorkType);
        Assert.Equal(WorkOrderStatus.Failed, workOrder.Status);
        Assert.Equal(FFmpegManager.UnresolvedReferenceNote, workOrder.Note);
        harness.Api.Verify(a => a.UpdateWorkOrderAsync(It.IsAny<WorkOrderModel>()), Times.Never);
        harness.Api.Verify(a => a.UpdateFileAsync(It.IsAny<ContentModel>(), It.IsAny<bool>(), It.IsAny<int?>()), Times.Never);
        harness.Listener.Verify(l => l.Commit(It.IsAny<ConsumeResult<string, IndexRequestModel>>()), Times.Once);
        Assert.Equal(0, harness.Manager.State.Failures);
    }

    [Fact]
    public async Task OutsideRoot_TwoMessages_AddOneWorkOrder()
    {
        CreateFile(Path.Combine(_folder, "outside.mov"));
        using var harness = new Harness(_volume, StandIn(0), "../outside.mov");

        await harness.Manager.Handle(Harness.Message());
        await harness.Manager.Handle(Harness.Message());

        Assert.Empty(RecordedRuns());
        var workOrder = Assert.Single(harness.AddedWorkOrders);
        Assert.Equal(WorkOrderStatus.Failed, workOrder.Status);
        Assert.Equal(FFmpegManager.UnresolvedReferenceNote, workOrder.Note);
        harness.Api.Verify(a => a.AddWorkOrderAsync(It.IsAny<WorkOrderModel>()), Times.Once);
        harness.Listener.Verify(l => l.Commit(It.IsAny<ConsumeResult<string, IndexRequestModel>>()), Times.Exactly(2));
    }

    [Fact]
    public async Task RepeatedExtension_ChangesOnlyTheLast()
    {
        var source = CreateFile(Path.Combine(_volume, "clips", "interview.mov.mov"));
        var output = Path.Combine(_volume, "clips", "interview.mov.mp3");
        using var harness = new Harness(_volume, StandIn(0), "clips/interview.mov.mov");

        await harness.Manager.Handle(Harness.Message());

        var arguments = Assert.Single(RecordedRuns());
        Assert.Equal(source, arguments[4]);
        Assert.Equal(output, arguments[^1]);
        Assert.Equal(new[] { "clips/interview.mov.mp3" }, harness.UpdatedPaths);
        Assert.Equal("interview.mov.mp3", harness.Content.FileReferences.First().FileName);
    }

    [Fact]
    public async Task FailedConversion_LeavesFileReferenceUnchanged()
    {
        CreateFile(Path.Combine(_volume, "evening.mov"));
        using var harness = new Harness(_volume, StandIn(1), "evening.mov");

        await harness.Manager.Handle(Harness.Message());

        Assert.Single(RecordedRuns());
        Assert.Empty(harness.UpdatedPaths);
        Assert.Equal("evening.mov", harness.Content.FileReferences.First().Path);
        harness.Listener.Verify(l => l.Commit(It.IsAny<ConsumeResult<string, IndexRequestModel>>()), Times.Once);
    }
    #endregion

    #region Helpers
    private static string CreateFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "media");
        return path;
    }

    /// <summary>
    /// A script that appends its arguments to the arguments file, one run per line with each argument ended by a NUL, and exits with 'exitCode'.
    /// </summary>
    /// <param name="exitCode"></param>
    /// <returns>The path of the script.</returns>
    private string StandIn(int exitCode)
    {
        var path = Path.Combine(_folder, "ffmpeg-stand-in");
        File.WriteAllText(path, $"""
            #!{Shell}
            for argument in "$@"; do printf '%s\0' "$argument" >> '{_argumentsFile}'; done
            printf '\n' >> '{_argumentsFile}'
            echo 'stand-in error output' >&2
            exit {exitCode}

            """.ReplaceLineEndings("\n"));
        // The constructor skips these tests on Windows.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    /// <summary>
    /// The arguments of each run of the stand-in.
    /// </summary>
    /// <returns></returns>
    private List<string[]> RecordedRuns()
    {
        if (!File.Exists(_argumentsFile)) return [];
        return File.ReadAllText(_argumentsFile, Encoding.UTF8)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(run => run.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            .ToList();
    }
    #endregion
}
