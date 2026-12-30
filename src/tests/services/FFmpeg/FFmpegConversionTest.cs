using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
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
    private const long OtherContentId = 43;

    /// <summary>
    /// How long a test waits for a held handler to finish once it is released. Nothing waits this long when it works.
    /// </summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(2);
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
        harness.Logger)
    {
        public Task Handle(ConsumeResult<string, IndexRequestModel> result) => HandleMessageAsync(result);
    }

    /// <summary>
    /// A logger that keeps the information lines it is given.
    /// </summary>
    private sealed class RecordingLogger : ILogger<FFmpegManager>
    {
        private readonly List<string> _lines = [];

        public IReadOnlyList<string> InformationLines
        {
            get
            {
                lock (_lines) return [.. _lines];
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel != LogLevel.Information) return;
            lock (_lines) _lines.Add(formatter(state, exception));
        }
    }

    /// <summary>
    /// Holds the read of one content until the test releases it.
    /// </summary>
    private sealed class ReadGate
    {
        /// <summary>
        /// Completed when a handler has reached the read.
        /// </summary>
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Completed by the test to let the read return.
        /// </summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Harness : IDisposable
    {
        private readonly HttpClient _http = new();
        private readonly object _lock = new();
        private readonly Dictionary<long, ContentModel> _contents = [];
        private readonly Dictionary<long, ReadGate> _gates = [];
        private readonly List<WorkOrderModel> _workOrders = [];
        private readonly List<string> _updatedPaths = [];

        public Mock<IApiService> Api { get; } = new();
        public Mock<IKafkaListener<string, IndexRequestModel>> Listener { get; } = new();
        public Mock<IChesService> Ches { get; } = new();
        public RecordingLogger Logger { get; } = new();
        public FFmpegOptions Options { get; }
        public ContentModel Content { get; }
        public Manager Manager { get; }

        /// <summary>
        /// get/set - The content ids whose next read returns no content.
        /// </summary>
        public HashSet<long> Missing { get; } = [];

        /// <summary>
        /// get/set - The failure the next content read throws.
        /// </summary>
        public Exception? NextReadFailure { get; set; }

        public List<WorkOrderModel> AddedWorkOrders
        {
            get
            {
                lock (_lock) return [.. _workOrders];
            }
        }

        public List<string> UpdatedPaths
        {
            get
            {
                lock (_lock) return [.. _updatedPaths];
            }
        }

        public Harness(string volume, string executable, string storedPath)
        {
            this.Options = new FFmpegOptions
            {
                VolumePath = volume,
                FFmpegPath = executable,
                // The update loop runs once.
                RetryUpdateLimit = 0,
                // A failed message does not stop the service during a test.
                MaxFailureLimit = 100,
                Converters = [new ConverterOptions { MediaTypeId = MediaTypeId, FromFormat = ".mov", ToFormat = ".mp3" }],
            };
            this.Content = AddContent(ContentId, storedPath);
            this.Api.Setup(a => a.OpenClient.Client).Returns(_http);
            this.Api.Setup(a => a.FindContentByIdAsync(It.IsAny<long>(), It.IsAny<bool>())).Returns((long id, bool _) => ReadContentAsync(id));
            // The API returns the work orders added so far.
            this.Api.Setup(a => a.FindWorkOrderForContentIdAsync(It.IsAny<long>()))
                .ReturnsAsync((long id) =>
                {
                    lock (_lock) return _workOrders.Where(wo => wo.ContentId == id).ToArray();
                });
            this.Api.Setup(a => a.AddWorkOrderAsync(It.IsAny<WorkOrderModel>()))
                .ReturnsAsync((WorkOrderModel workOrder) =>
                {
                    lock (_lock)
                    {
                        _workOrders.Add(workOrder);
                        workOrder.Id = _workOrders.Count;
                    }
                    return workOrder;
                });
            this.Api.Setup(a => a.UpdateWorkOrderAsync(It.IsAny<WorkOrderModel>())).ReturnsAsync((WorkOrderModel workOrder) => workOrder);
            this.Api.Setup(a => a.UpdateFileAsync(It.IsAny<ContentModel>(), It.IsAny<bool>(), It.IsAny<int?>()))
                .ReturnsAsync((ContentModel content, bool _, int? _) =>
                {
                    lock (_lock) _updatedPaths.Add(content.FileReferences.First().Path);
                    return content;
                });
            this.Manager = new Manager(this);
        }

        /// <summary>
        /// Add a content with one file reference.
        /// </summary>
        /// <param name="id"></param>
        /// <param name="storedPath"></param>
        /// <returns></returns>
        public ContentModel AddContent(long id, string storedPath)
        {
            var content = new ContentModel
            {
                Id = id,
                MediaTypeId = MediaTypeId,
                FileReferences = [new FileReferenceModel { ContentId = id, Path = storedPath, FileName = Path.GetFileName(storedPath) }],
            };
            lock (_lock) _contents[id] = content;
            return content;
        }

        /// <summary>
        /// Hold the next read of the content until the test releases the gate.
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public ReadGate HoldNextRead(long id)
        {
            var gate = new ReadGate();
            lock (_lock) _gates[id] = gate;
            return gate;
        }

        private async Task<ContentModel?> ReadContentAsync(long id)
        {
            ReadGate? gate;
            Exception? failure;
            bool missing;
            lock (_lock)
            {
                _gates.Remove(id, out gate);
                failure = this.NextReadFailure;
                this.NextReadFailure = null;
                missing = this.Missing.Remove(id);
            }
            if (gate != null)
            {
                gate.Reached.TrySetResult();
                await gate.Release.Task;
            }
            if (failure != null) throw failure;
            if (missing) return null;
            lock (_lock) return _contents.GetValueOrDefault(id);
        }

        public static ConsumeResult<string, IndexRequestModel> Message(long id = ContentId) => new()
        {
            Message = new Message<string, IndexRequestModel> { Key = $"{id}", Value = new IndexRequestModel(id) },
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

    [Fact]
    public async Task SameContent_WhileHandled_SkipsSecondMessage()
    {
        CreateFile(Path.Combine(_volume, "noon.mov"));
        using var harness = new Harness(_volume, StandIn(0), "noon.mov");
        var gate = harness.HoldNextRead(ContentId);
        var first = Harness.Message();
        var second = Harness.Message();

        var firstHandled = harness.Manager.Handle(first);
        await gate.Reached.Task.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
        await harness.Manager.Handle(second);

        // The second message reads nothing, is committed and resumes the listener while the first is held.
        Assert.False(firstHandled.IsCompleted);
        harness.Api.Verify(a => a.FindContentByIdAsync(ContentId, It.IsAny<bool>()), Times.Once);
        harness.Api.Verify(a => a.FindWorkOrderForContentIdAsync(It.IsAny<long>()), Times.Never);
        harness.Listener.Verify(l => l.Commit(second), Times.Once);
        harness.Listener.Verify(l => l.Commit(first), Times.Never);
        harness.Listener.Verify(l => l.Resume(), Times.Once);
        var line = Assert.Single(harness.Logger.InformationLines, l => l.StartsWith("Content is already being converted, message skipped."));
        Assert.Contains($"Content ID: {ContentId}", line);

        gate.Release.SetResult();
        await firstHandled.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);

        Assert.Single(RecordedRuns());
        var workOrder = Assert.Single(harness.AddedWorkOrders);
        Assert.Equal(WorkOrderStatus.Completed, workOrder.Status);
        harness.Listener.Verify(l => l.Commit(first), Times.Once);
        Assert.Equal(0, harness.Manager.State.Failures);
    }

    [Fact]
    public async Task DifferentContents_WhileHandled_BothProceed()
    {
        CreateFile(Path.Combine(_volume, "first.mov"));
        CreateFile(Path.Combine(_volume, "second.mov"));
        using var harness = new Harness(_volume, StandIn(0), "first.mov");
        harness.AddContent(OtherContentId, "second.mov");
        var gate = harness.HoldNextRead(ContentId);

        var firstHandled = harness.Manager.Handle(Harness.Message(ContentId));
        await gate.Reached.Task.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
        // The other content is converted while the first is held.
        await harness.Manager.Handle(Harness.Message(OtherContentId));

        Assert.False(firstHandled.IsCompleted);
        Assert.Equal(new[] { Path.Combine(_volume, "second.mov") }, RecordedRuns().Select(run => run[4]));

        gate.Release.SetResult();
        await firstHandled.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { Path.Combine(_volume, "second.mov"), Path.Combine(_volume, "first.mov") }, RecordedRuns().Select(run => run[4]));
        Assert.Equal(2, harness.AddedWorkOrders.Count);
        Assert.DoesNotContain(harness.Logger.InformationLines, l => l.StartsWith("Content is already being converted"));
        harness.Listener.Verify(l => l.Commit(It.IsAny<ConsumeResult<string, IndexRequestModel>>()), Times.Exactly(2));
    }

    [Fact]
    public async Task SameContent_AfterFailure_IsHandled()
    {
        CreateFile(Path.Combine(_volume, "late.mov"));
        using var harness = new Harness(_volume, StandIn(0), "late.mov");
        harness.NextReadFailure = new InvalidOperationException("The service API is unavailable.");
        var first = Harness.Message();
        var second = Harness.Message();

        await harness.Manager.Handle(first);

        harness.Listener.Verify(l => l.Commit(first), Times.Never);
        Assert.Equal(1, harness.Manager.State.Failures);

        await harness.Manager.Handle(second);

        Assert.Single(RecordedRuns());
        Assert.Single(harness.AddedWorkOrders);
        harness.Listener.Verify(l => l.Commit(second), Times.Once);
        Assert.DoesNotContain(harness.Logger.InformationLines, l => l.StartsWith("Content is already being converted"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("noConverter")]
    public async Task SameContent_AfterEarlyReturn_IsHandled(string earlyReturn)
    {
        CreateFile(Path.Combine(_volume, "weekend.mov"));
        using var harness = new Harness(_volume, StandIn(0), "weekend.mov");
        if (earlyReturn == "missing") harness.Missing.Add(ContentId);
        else harness.Content.MediaTypeId = MediaTypeId + 1;
        var first = Harness.Message();
        var second = Harness.Message();

        await harness.Manager.Handle(first);

        Assert.Empty(RecordedRuns());
        Assert.Empty(harness.AddedWorkOrders);
        harness.Listener.Verify(l => l.Commit(first), Times.Once);

        harness.Content.MediaTypeId = MediaTypeId;
        await harness.Manager.Handle(second);

        Assert.Single(RecordedRuns());
        Assert.Single(harness.AddedWorkOrders);
        harness.Listener.Verify(l => l.Commit(second), Times.Once);
        Assert.DoesNotContain(harness.Logger.InformationLines, l => l.StartsWith("Content is already being converted"));
    }

    [Fact]
    public async Task SameContent_AfterFirstFinished_FollowsExistingRules()
    {
        CreateFile(Path.Combine(_volume, "night.mov"));
        using var harness = new Harness(_volume, StandIn(0), "night.mov");
        var first = Harness.Message();
        var second = Harness.Message();

        await harness.Manager.Handle(first);
        await harness.Manager.Handle(second);

        // The second message is read and handled; the reference is now an mp3 file, which has no converter.
        harness.Api.Verify(a => a.FindContentByIdAsync(ContentId, It.IsAny<bool>()), Times.Exactly(3));
        harness.Api.Verify(a => a.FindWorkOrderForContentIdAsync(ContentId), Times.Exactly(2));
        Assert.Single(RecordedRuns());
        Assert.Single(harness.AddedWorkOrders);
        Assert.Equal("night.mp3", harness.Content.FileReferences.First().Path);
        harness.Listener.Verify(l => l.Commit(second), Times.Once);
        Assert.DoesNotContain(harness.Logger.InformationLines, l => l.StartsWith("Content is already being converted"));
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
