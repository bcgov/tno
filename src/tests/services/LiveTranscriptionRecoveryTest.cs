using Confluent.Kafka;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TNO.API.Models.Live;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Ches.Models;
using TNO.Core.Storage.Live;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services;
using TNO.Services.Controllers;
using TNO.Services.LiveTranscription;
using TNO.Services.LiveTranscription.Config;
using TNO.Services.LiveTranscription.Recognition;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace TNO.Test.Services;

/// <summary>
/// LiveTranscriptionManager: failing to delete expired audio does not stop live transcription, and a service that
/// has stopped reports itself as unhealthy so that it is replaced.
/// </summary>
public class LiveTranscriptionRecoveryTest
{
    private sealed class Manager(Harness harness) : LiveTranscriptionManager(
        harness.Listener.Object,
        harness.Store.Object,
        new LiveSpeechRecognizerFactory(MsOptions.Create(harness.Options), NullLoggerFactory.Instance),
        harness.Api.Object,
        harness.Ches.Object,
        MsOptions.Create(new ChesOptions { From = "from@test.com" }),
        MsOptions.Create(harness.Options),
        NullLogger<LiveTranscriptionManager>.Instance)
    {
        public Task RunOnce() => RunOnceAsync();
    }

    private sealed class Harness : IDisposable
    {
        private readonly HttpClient _http = new();

        public Mock<IApiService> Api { get; } = new();
        public Mock<IKafkaListener<string, LiveAudioRequestModel>> Listener { get; } = new();
        public Mock<ILiveMediaStore> Store { get; } = new();
        public Mock<IChesService> Ches { get; } = new();
        public LiveTranscriptionOptions Options { get; } = new() { MaxFailureLimit = 1, SendEmailOnFailure = true, EmailTo = "support@test.com" };
        public Manager Manager { get; }

        public Harness()
        {
            this.Api.Setup(a => a.OpenClient.Client).Returns(_http);
            this.Api.Setup(a => a.FindLiveEventsAsync()).ReturnsAsync([]);
            // Events 4 and 5 were deleted by an editor, 6 can still be replayed.
            this.Api.Setup(a => a.GetLiveEventAsync(It.IsAny<int>())).ReturnsAsync((int id) => id == 6
                ? new LiveEventModel { Id = 6, Status = LiveEventStatus.Ended, ReplayUntil = DateTime.UtcNow.AddDays(1) }
                : null);
            this.Store.Setup(s => s.ListAsync("", It.IsAny<CancellationToken>())).ReturnsAsync(["4/0.ts", "4/1.ts", "5/0.ts", "6/0.ts"]);
            // A consumer that never receives anything, so starting it does not spin.
            this.Listener.Setup(l => l.ConsumeAsync(It.IsAny<Func<ConsumeResult<string, LiveAudioRequestModel>, Task>>(), It.IsAny<CancellationToken>()))
                .Returns(new TaskCompletionSource().Task);
            this.Manager = new Manager(this);
        }

        public void Dispose() => _http.Dispose();
    }

    private static int Status(Manager manager) => Assert.IsType<JsonResult>(new HealthController(manager).Health()).StatusCode ?? 0;

    [Fact]
    public async Task ExpiredAudioThatCannotBeDeletedDoesNotStopTheService()
    {
        using var harness = new Harness();
        harness.Store.Setup(s => s.DeletePrefixAsync(LiveMediaKey.EventPrefix(4), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Missing required header for this request: Content-MD5"));

        await harness.Manager.RunOnce();

        Assert.Equal(ServiceStatus.Running, harness.Manager.State.Status);
        Assert.Equal(0, harness.Manager.State.Failures);
        // The other expired event is still deleted, and the one that can be replayed is kept.
        harness.Store.Verify(s => s.DeletePrefixAsync(LiveMediaKey.EventPrefix(5), It.IsAny<CancellationToken>()), Times.Once);
        harness.Store.Verify(s => s.DeletePrefixAsync(LiveMediaKey.EventPrefix(6), It.IsAny<CancellationToken>()), Times.Never);
        harness.Ches.Verify(c => c.SendEmailAsync(It.IsAny<IEmail>()), Times.Once);
    }

    [Fact]
    public async Task StorageThatCannotBeListedDoesNotStopTheService()
    {
        using var harness = new Harness();
        harness.Store.Setup(s => s.ListAsync("", It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Storage is unavailable"));

        await harness.Manager.RunOnce();

        Assert.Equal(ServiceStatus.Running, harness.Manager.State.Status);
        Assert.Equal(0, harness.Manager.State.Failures);
        harness.Ches.Verify(c => c.SendEmailAsync(It.IsAny<IEmail>()), Times.Once);
    }

    [Fact]
    public async Task HealthFailsOnceTheServiceHasFailed()
    {
        using var harness = new Harness();
        await harness.Manager.RunOnce();
        Assert.Equal(200, Status(harness.Manager));

        harness.Manager.State.RecordFailure();
        await harness.Manager.RunOnce();

        Assert.Equal(ServiceStatus.Failed, harness.Manager.State.Status);
        Assert.Equal(503, Status(harness.Manager));
        Assert.Contains("Failed", harness.Manager.HealthFailureReason);
        harness.Listener.Verify(l => l.Stop(), Times.Once);
    }

    [Fact]
    public async Task HealthSucceedsWhileTheServiceIsPausedOnPurpose()
    {
        using var harness = new Harness();
        harness.Manager.State.Pause();
        await harness.Manager.RunOnce();

        Assert.Equal(ServiceStatus.Paused, harness.Manager.State.Status);
        Assert.Equal(200, Status(harness.Manager));
    }
}
