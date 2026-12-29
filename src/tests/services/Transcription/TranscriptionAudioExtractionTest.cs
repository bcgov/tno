using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TNO.API.Areas.Services.Models.Content;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Core.Storage;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.Transcription;
using TNO.Services.Transcription.Config;
using ApiWorkOrderModel = TNO.API.Areas.Services.Models.WorkOrder.WorkOrderModel;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace TNO.Test.Services.Transcription;

/// <summary>
/// TranscriptionManager: the approval of the content and the state of its work order are checked before its file is
/// downloaded or converted, audio is extracted by starting the ffmpeg executable directly with its argument list, and
/// each job keeps its files in a temporary directory of its own that is removed when the job ends.
/// The executable is a script that records the arguments it receives and copies its input to its output, so FFmpeg is
/// not needed. Speech recognition is replaced by a function of the test.
/// </summary>
public sealed class TranscriptionAudioExtractionTest : IDisposable
{
    #region Variables
    private const string Shell = "/bin/sh";
    private const long ContentId = 42;
    private const long WorkOrderId = 7;
    private const string Transcript = "Good morning.";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(2);
    private readonly string _folder;
    private readonly string _volume;
    private readonly string _runsFolder;
    #endregion

    #region Classes
    private sealed class Manager(Harness harness) : TranscriptionManager(
        harness.Listener.Object,
        harness.Api.Object,
        harness.Ches.Object,
        MsOptions.Create(new ChesOptions { From = "from@test.com" }),
        MsOptions.Create(harness.Options),
        NullLogger<TranscriptionManager>.Instance,
        harness.S3.Object)
    {
        public Task Handle(ConsumeResult<string, TranscriptRequestModel> result) => HandleMessageAsync(result);

        protected override Task<string> RequestTranscriptionAsync(long id, byte[] data, string language = "en-CA")
        {
            harness.TranscribedAudio.Add(data);
            return harness.Transcribe(data);
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly HttpClient _http = new();

        public Mock<IApiService> Api { get; } = new();
        public Mock<IKafkaListener<string, TranscriptRequestModel>> Listener { get; } = new();
        public Mock<IChesService> Ches { get; } = new();
        public Mock<IS3StorageService> S3 { get; } = new();
        public TranscriptionOptions Options { get; }
        public ContentModel Content { get; }

        /// <summary>
        /// get/set - The status of the work order in the API.
        /// </summary>
        public WorkOrderStatus Status { get; set; }

        /// <summary>
        /// get - Each status the manager saved to the work order, in order.
        /// </summary>
        public List<WorkOrderStatus> StatusUpdates { get; } = [];

        /// <summary>
        /// get - The audio of each speech recognition request.
        /// </summary>
        public List<byte[]> TranscribedAudio { get; } = [];

        /// <summary>
        /// get - Each transcript the manager saved to the content.
        /// </summary>
        public List<string> SavedTranscripts { get; } = [];

        /// <summary>
        /// get/set - The stand-in for speech recognition.
        /// </summary>
        public Func<byte[], Task<string>> Transcribe { get; set; } = _ => Task.FromResult(Transcript);

        public Manager Manager { get; }

        public Harness(string volume, string executable, FileReferenceModel reference, bool isApproved = false, WorkOrderStatus status = WorkOrderStatus.Submitted)
        {
            this.Options = new TranscriptionOptions
            {
                VolumePath = volume,
                FFmpegPath = executable,
                ConvertToAudio = ["mp4", "mov", "m4a"],
            };
            this.Content = new ContentModel
            {
                Id = ContentId,
                IsApproved = isApproved,
                FileReferences = [reference],
            };
            this.Status = status;
            this.Api.Setup(a => a.OpenClient.Client).Returns(_http);
            this.Api.Setup(a => a.FindContentByIdAsync(ContentId, It.IsAny<bool>())).ReturnsAsync(() => this.Content);
            this.Api.Setup(a => a.FindWorkOrderAsync(WorkOrderId))
                .ReturnsAsync(() => new ApiWorkOrderModel { Id = WorkOrderId, WorkType = WorkOrderType.Transcription, Status = this.Status, ContentId = ContentId });
            this.Api.Setup(a => a.UpdateWorkOrderAsync(It.IsAny<ApiWorkOrderModel>()))
                .ReturnsAsync((ApiWorkOrderModel workOrder) =>
                {
                    this.StatusUpdates.Add(workOrder.Status);
                    this.Status = workOrder.Status;
                    return workOrder;
                });
            this.Api.Setup(a => a.UpdateContentAsync(It.IsAny<ContentModel>(), It.IsAny<bool>(), It.IsAny<int?>(), It.IsAny<string?>()))
                .ReturnsAsync((ContentModel content, bool _, int? _, string? _) =>
                {
                    this.SavedTranscripts.Add(content.Body);
                    return content;
                });
            this.Manager = new Manager(this);
        }

        /// <summary>
        /// Make S3 return 'data' for 'key'.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="data"></param>
        public void StoreInS3(string key, string data)
        {
            this.S3.Setup(s => s.DownloadFromS3Async(key)).ReturnsAsync(() => new MemoryStream(Encoding.UTF8.GetBytes(data)));
        }

        public static ConsumeResult<string, TranscriptRequestModel> Message(long workOrderId = WorkOrderId) => new()
        {
            Message = new Message<string, TranscriptRequestModel> { Key = $"{ContentId}", Value = new TranscriptRequestModel(workOrderId, ContentId, null, "") },
        };

        public void VerifyCommitted(Times times)
        {
            this.Listener.Verify(l => l.Commit(It.IsAny<ConsumeResult<string, TranscriptRequestModel>>()), times);
        }

        public void Dispose() => _http.Dispose();
    }
    #endregion

    #region Constructors
    public TranscriptionAudioExtractionTest()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in for ffmpeg is a shell script.");
        Assert.SkipUnless(File.Exists(Shell), $"The stand-in for ffmpeg runs with {Shell}.");
        _folder = Directory.CreateTempSubdirectory("tno-transcription-test-").FullName;
        _volume = Directory.CreateDirectory(Path.Combine(_folder, "volume")).FullName;
        _runsFolder = Directory.CreateDirectory(Path.Combine(_folder, "runs")).FullName;
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }
    #endregion

    #region Tests
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApprovedContent_StartsNoDownloadAndNoProcess(bool inS3)
    {
        using var harness = new Harness(_volume, StandIn(0), VideoReference(inS3), isApproved: true);
        harness.StoreInS3("2026/12/29/clip.mp4", "video");

        await harness.Manager.Handle(Harness.Message());

        harness.S3.Verify(s => s.DownloadFromS3Async(It.IsAny<string>()), Times.Never);
        Assert.Empty(RecordedRuns());
        Assert.Empty(JobDirectories());
        Assert.Empty(harness.TranscribedAudio);
        Assert.Equal(new[] { WorkOrderStatus.Cancelled }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }

    [Theory]
    [InlineData(WorkOrderStatus.Cancelled, true)]
    [InlineData(WorkOrderStatus.Cancelled, false)]
    [InlineData(WorkOrderStatus.Completed, true)]
    [InlineData(WorkOrderStatus.Completed, false)]
    public async Task CancelledOrCompletedWorkOrder_StartsNoDownloadAndNoProcess(WorkOrderStatus status, bool inS3)
    {
        using var harness = new Harness(_volume, StandIn(0), VideoReference(inS3), status: status);
        harness.StoreInS3("2026/12/29/clip.mp4", "video");

        await harness.Manager.Handle(Harness.Message());

        harness.S3.Verify(s => s.DownloadFromS3Async(It.IsAny<string>()), Times.Never);
        Assert.Empty(RecordedRuns());
        Assert.Empty(JobDirectories());
        Assert.Empty(harness.TranscribedAudio);
        Assert.Empty(harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestWithoutWorkOrder_StartsNoDownloadAndNoProcess(bool inS3)
    {
        using var harness = new Harness(_volume, StandIn(0), VideoReference(inS3));
        harness.StoreInS3("2026/12/29/clip.mp4", "video");

        await harness.Manager.Handle(Harness.Message(workOrderId: 0));

        harness.S3.Verify(s => s.DownloadFromS3Async(It.IsAny<string>()), Times.Never);
        Assert.Empty(RecordedRuns());
        Assert.Empty(JobDirectories());
        Assert.Empty(harness.TranscribedAudio);
        Assert.Empty(harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }

    [Fact]
    public async Task LocalVideo_StartsOneProcessWithExtractAudioArguments()
    {
        var source = CreateFile(Path.Combine(_volume, "2026", "12", "29", "morning show's clip.mp4"), "local video");
        using var harness = new Harness(_volume, StandIn(0), LocalReference("/2026/12/29/morning show's clip.mp4"));

        await harness.Manager.Handle(Harness.Message());

        var arguments = Assert.Single(RecordedRuns());
        Assert.Equal(7, arguments.Length);
        Assert.Equal(new[] { "-nostdin", "-protocol_whitelist", "file", "-i", source, "-y" }, arguments[..6]);
        // The audio is written to a directory of the job under the volume's temporary directory.
        var jobDirectory = Path.GetDirectoryName(arguments[6])!;
        Assert.Equal(Path.Combine(_volume, "temp"), Path.GetDirectoryName(jobDirectory));
        Assert.Matches("^[0-9a-f]{32}$", Path.GetFileName(jobDirectory));
        Assert.Equal("audio.mp3", Path.GetFileName(arguments[6]));
        // The stand-in copies its input to its output, so the audio sent for recognition is what the process wrote.
        Assert.Equal("local video", Encoding.UTF8.GetString(Assert.Single(harness.TranscribedAudio)));
        Assert.Equal(new[] { Transcript }, harness.SavedTranscripts);
        Assert.Equal(new[] { WorkOrderStatus.InProgress, WorkOrderStatus.Completed }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
        Assert.Empty(JobDirectories());
        Assert.Equal(new[] { source }, Directory.GetFiles(Path.GetDirectoryName(source)!));
    }

    [Fact]
    public async Task S3Video_IsDownloadedIntoTheJobDirectory()
    {
        using var harness = new Harness(_volume, StandIn(0), S3Reference("2026/12/29/clip.mp4"));
        harness.StoreInS3("2026/12/29/clip.mp4", "s3 video");

        await harness.Manager.Handle(Harness.Message());

        harness.S3.Verify(s => s.DownloadFromS3Async("2026/12/29/clip.mp4"), Times.Once);
        var arguments = Assert.Single(RecordedRuns());
        Assert.Equal(7, arguments.Length);
        var jobDirectory = Path.GetDirectoryName(arguments[4])!;
        Assert.Equal(Path.Combine(_volume, "temp"), Path.GetDirectoryName(jobDirectory));
        Assert.Equal(
            new[] { "-nostdin", "-protocol_whitelist", "file", "-i", Path.Combine(jobDirectory, "source.mp4"), "-y", Path.Combine(jobDirectory, "audio.mp3") },
            arguments);
        Assert.Equal("s3 video", Encoding.UTF8.GetString(Assert.Single(harness.TranscribedAudio)));
        Assert.Equal(new[] { WorkOrderStatus.InProgress, WorkOrderStatus.Completed }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
        Assert.Empty(JobDirectories());
    }

    [Fact]
    public async Task LocalAudio_IsTranscribedWithoutAProcessOrJobDirectory()
    {
        CreateFile(Path.Combine(_volume, "radio", "news.mp3"), "local audio");
        using var harness = new Harness(_volume, StandIn(0), LocalReference("radio/news.mp3"));

        await harness.Manager.Handle(Harness.Message());

        Assert.Empty(RecordedRuns());
        Assert.False(Directory.Exists(Path.Combine(_volume, "temp")));
        Assert.Equal("local audio", Encoding.UTF8.GetString(Assert.Single(harness.TranscribedAudio)));
        Assert.Equal(new[] { WorkOrderStatus.InProgress, WorkOrderStatus.Completed }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }

    [Fact]
    public async Task TwoJobsWithTheSameFileName_UseSeparatePaths()
    {
        var executable = StandIn(0);
        using var first = new Harness(_volume, executable, S3Reference("morning/clip.mp4"));
        using var second = new Harness(_volume, executable, S3Reference("evening/clip.mp4"));
        first.StoreInS3("morning/clip.mp4", "morning video");
        second.StoreInS3("evening/clip.mp4", "evening video");
        // Both jobs wait in speech recognition until the test has seen their files, so the files of both exist at the same time.
        var firstArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Transcribe = async _ =>
        {
            firstArrived.SetResult();
            await release.Task.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
            return Transcript;
        };
        second.Transcribe = async _ =>
        {
            secondArrived.SetResult();
            await release.Task.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
            return Transcript;
        };

        var jobs = Task.WhenAll(first.Manager.Handle(Harness.Message()), second.Manager.Handle(Harness.Message()));
        var bothArrived = Task.WhenAll(firstArrived.Task, secondArrived.Task);
        var reached = await Task.WhenAny(bothArrived, jobs).WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
        var directoriesDuringJobs = JobDirectories();
        release.SetResult();
        await jobs;

        Assert.Same(bothArrived, reached);
        var runs = RecordedRuns();
        Assert.Equal(2, runs.Count);
        Assert.All(runs, arguments => Assert.Equal("source.mp4", Path.GetFileName(arguments[4])));
        Assert.Equal(2, runs.Select(arguments => arguments[4]).Distinct().Count());
        Assert.Equal(2, runs.Select(arguments => arguments[6]).Distinct().Count());
        Assert.Equal(2, directoriesDuringJobs.Length);
        // Each job transcribed the audio of its own file.
        Assert.Equal("morning video", Encoding.UTF8.GetString(Assert.Single(first.TranscribedAudio)));
        Assert.Equal("evening video", Encoding.UTF8.GetString(Assert.Single(second.TranscribedAudio)));
        Assert.Equal(new[] { Transcript }, first.SavedTranscripts);
        Assert.Equal(new[] { Transcript }, second.SavedTranscripts);
        Assert.Empty(JobDirectories());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedExtraction_RemovesTheJobDirectory(bool inS3)
    {
        using var harness = new Harness(_volume, StandIn(1), VideoReference(inS3));
        harness.StoreInS3("2026/12/29/clip.mp4", "video");

        await harness.Manager.Handle(Harness.Message());

        Assert.Single(RecordedRuns());
        Assert.Empty(JobDirectories());
        Assert.Empty(harness.TranscribedAudio);
        Assert.Empty(harness.SavedTranscripts);
        // The work order is left as it was, and the message is not received again.
        Assert.Empty(harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
        Assert.Equal(0, harness.Manager.State.Failures);
    }

    [Fact]
    public async Task ExecutableThatCannotStart_IsAFailedExtraction()
    {
        CreateFile(Path.Combine(_volume, "2026", "12", "29", "clip.mp4"), "video");
        using var harness = new Harness(_volume, Path.Combine(_folder, "no-such-executable"), LocalReference("2026/12/29/clip.mp4"));

        await harness.Manager.Handle(Harness.Message());

        Assert.Empty(JobDirectories());
        Assert.Empty(harness.TranscribedAudio);
        Assert.Empty(harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
        Assert.Equal(0, harness.Manager.State.Failures);
    }

    [Fact]
    public async Task FailedDownload_RemovesTheJobDirectory()
    {
        using var harness = new Harness(_volume, StandIn(0), S3Reference("2026/12/29/clip.mp4"));
        harness.S3.Setup(s => s.DownloadFromS3Async("2026/12/29/clip.mp4")).ThrowsAsync(new IOException("The connection was closed."));

        await harness.Manager.Handle(Harness.Message());

        Assert.Empty(RecordedRuns());
        Assert.Empty(JobDirectories());
        // The failure is recorded and the message is not committed, as for any failure while handling a message.
        harness.VerifyCommitted(Times.Never());
        Assert.Equal(1, harness.Manager.State.Failures);
    }

    [Fact]
    public async Task FailedTranscription_RemovesTheJobDirectory()
    {
        using var harness = new Harness(_volume, StandIn(0), S3Reference("2026/12/29/clip.mp4"));
        harness.StoreInS3("2026/12/29/clip.mp4", "video");
        var directoriesDuringJob = Array.Empty<string>();
        harness.Transcribe = _ =>
        {
            directoriesDuringJob = JobDirectories();
            throw new InvalidOperationException("Speech recognition stopped.");
        };

        await harness.Manager.Handle(Harness.Message());

        Assert.Single(directoriesDuringJob);
        Assert.Empty(JobDirectories());
        Assert.Equal(new[] { WorkOrderStatus.InProgress }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Never());
        Assert.Equal(1, harness.Manager.State.Failures);
    }

    [Fact]
    public async Task WorkOrderCancelledDuringTranscription_RemovesTheJobDirectory()
    {
        using var harness = new Harness(_volume, StandIn(0), S3Reference("2026/12/29/clip.mp4"));
        harness.StoreInS3("2026/12/29/clip.mp4", "video");
        var directoriesDuringJob = Array.Empty<string>();
        harness.Transcribe = _ =>
        {
            directoriesDuringJob = JobDirectories();
            // An editor cancels the work order while the audio is being transcribed.
            harness.Status = WorkOrderStatus.Cancelled;
            return Task.FromResult(Transcript);
        };

        await harness.Manager.Handle(Harness.Message());

        Assert.Single(directoriesDuringJob);
        Assert.Empty(JobDirectories());
        Assert.Empty(harness.SavedTranscripts);
        Assert.Equal(new[] { WorkOrderStatus.InProgress }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }

    [Fact]
    public async Task OutsideRoot_IsRefused()
    {
        // The file exists, so only its place outside the volume keeps it from being converted.
        CreateFile(Path.Combine(_folder, "outside.mp4"), "video");
        using var harness = new Harness(_volume, StandIn(0), LocalReference("../outside.mp4"));

        await harness.Manager.Handle(Harness.Message());

        Assert.Empty(RecordedRuns());
        Assert.Empty(JobDirectories());
        Assert.Empty(harness.TranscribedAudio);
        Assert.Equal(new[] { WorkOrderStatus.Failed }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/2026/12/29/clip.mp4")]
    [InlineData("2026/../../clip.mp4")]
    public async Task S3KeyThatIsNotRelative_IsNotDownloaded(string key)
    {
        using var harness = new Harness(_volume, StandIn(0), S3Reference(key));

        await harness.Manager.Handle(Harness.Message());

        harness.S3.Verify(s => s.DownloadFromS3Async(It.IsAny<string>()), Times.Never);
        Assert.Empty(RecordedRuns());
        Assert.Empty(JobDirectories());
        Assert.Empty(harness.TranscribedAudio);
        Assert.Equal(new[] { WorkOrderStatus.Failed }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }

    [Fact]
    public async Task MissingFile_FailsTheWorkOrder()
    {
        using var harness = new Harness(_volume, StandIn(0), LocalReference("2026/12/29/clip.mp4"));

        await harness.Manager.Handle(Harness.Message());

        Assert.Empty(RecordedRuns());
        Assert.Empty(JobDirectories());
        Assert.Equal(new[] { WorkOrderStatus.Failed }, harness.StatusUpdates);
        harness.VerifyCommitted(Times.Once());
    }
    #endregion

    #region Helpers
    private static string CreateFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static FileReferenceModel LocalReference(string path) => new()
    {
        ContentId = ContentId,
        Path = path,
        FileName = Path.GetFileName(path),
    };

    private static FileReferenceModel S3Reference(string key) => new()
    {
        ContentId = ContentId,
        Path = key,
        FileName = Path.GetFileName(key),
        IsSyncedToS3 = true,
        S3Path = key,
    };

    /// <summary>
    /// A reference to the video '2026/12/29/clip.mp4', either in S3 or as a file that exists in the volume.
    /// </summary>
    /// <param name="inS3"></param>
    /// <returns></returns>
    private FileReferenceModel VideoReference(bool inS3)
    {
        if (inS3) return S3Reference("2026/12/29/clip.mp4");
        CreateFile(Path.Combine(_volume, "2026", "12", "29", "clip.mp4"), "video");
        return LocalReference("2026/12/29/clip.mp4");
    }

    /// <summary>
    /// The temporary directories of jobs that exist in the volume.
    /// </summary>
    /// <returns></returns>
    private string[] JobDirectories()
    {
        var temp = Path.Combine(_volume, "temp");
        return Directory.Exists(temp) ? Directory.GetFileSystemEntries(temp) : [];
    }

    /// <summary>
    /// A script that writes its arguments, each ended by a NUL, to a file of its own run and exits with 'exitCode'.
    /// When it exits with zero it first copies its input (argument 5) to its output (argument 7).
    /// </summary>
    /// <param name="exitCode"></param>
    /// <returns>The path of the script.</returns>
    private string StandIn(int exitCode)
    {
        var path = Path.Combine(_folder, "ffmpeg-stand-in");
        var copy = exitCode == 0 ? """cp -- "$5" "$7" || exit 64""" : "";
        File.WriteAllText(path, $"""
            #!{Shell}
            for argument in "$@"; do printf '%s\0' "$argument" >> '{_runsFolder}'/run.$$; done
            echo 'stand-in error output' >&2
            {copy}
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
        return Directory.GetFiles(_runsFolder)
            .Select(run => File.ReadAllText(run, Encoding.UTF8).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            .ToList();
    }
    #endregion
}
