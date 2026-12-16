using System.Collections.Concurrent;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Core.Storage.Live;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.LiveTranscription.Config;
using TNO.Services.LiveTranscription.Recognition;
using TNO.Services.LiveTranscription.Sessions;
using TNO.Services.Managers;

namespace TNO.Services.LiveTranscription;

/// <summary>
/// LiveTranscriptionManager class, consumes the live audio topic and keeps one transcription session per live event.
/// Messages are handled one at a time, in order, so a source's segments and its start/stop messages stay ordered.
/// </summary>
public class LiveTranscriptionManager : ServiceManager<LiveTranscriptionOptions>, IServiceHealth
{
    #region Variables
    private readonly ILiveMediaStore _store;
    private readonly LiveSpeechRecognizerFactory _recognizerFactory;
    private readonly ConcurrentDictionary<int, LiveSession> _sessions = new();
    private readonly ConcurrentDictionary<int, Task> _finishing = new();
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    private CancellationTokenSource? _cancelToken;
    private Task? _consumer;
    private readonly TaskStatus[] _notRunning = new TaskStatus[] { TaskStatus.Canceled, TaskStatus.Faulted, TaskStatus.RanToCompletion };
    private DateTime _lastRetentionOn = DateTime.MinValue;
    private DateTime _lastLiveCheckOn = DateTime.MinValue;
    private int _retries = 0;
    #endregion

    #region Properties
    /// <summary>
    /// get - Kafka consumer.
    /// </summary>
    protected IKafkaListener<string, LiveAudioRequestModel> Listener { get; }

    /// <summary>
    /// get - The reason this worker must be replaced, or null while it is healthy.
    /// A failed service consumes no audio and does not resume on its own, so it is unhealthy straight away.
    /// The replacement continues live events from their saved state. A service paused or put to sleep on purpose is healthy.
    /// </summary>
    public string? HealthFailureReason => this.State.Status == ServiceStatus.Failed
        ? $"The service is in the '{ServiceStatus.Failed}' state and is not consuming live audio."
        : null;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveTranscriptionManager object, initializes with specified parameters.
    /// </summary>
    public LiveTranscriptionManager(
        IKafkaListener<string, LiveAudioRequestModel> listener,
        ILiveMediaStore store,
        LiveSpeechRecognizerFactory recognizerFactory,
        IApiService api,
        IChesService chesService,
        IOptions<ChesOptions> chesOptions,
        IOptions<LiveTranscriptionOptions> options,
        ILogger<LiveTranscriptionManager> logger)
        : base(api, chesService, chesOptions, options, logger)
    {
        _store = store;
        _recognizerFactory = recognizerFactory;
        this.Listener = listener;
        this.Listener.IsLongRunningJob = false;
        this.Listener.OnError += ListenerErrorHandler;
        this.Listener.OnStop += ListenerStopHandler;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Keep consuming, and check every live session for silence or the maximum duration.
    /// </summary>
    public override async Task RunAsync()
    {
        var delay = this.Options.DefaultDelayMS;
        while (true)
        {
            await RunOnceAsync();
            await Task.Delay(delay);
        }
    }

    /// <summary>
    /// Act on the current state of the service: stop when asked to, and otherwise make sure the Kafka consumer
    /// is running and do the housekeeping.
    /// </summary>
    protected async Task RunOnceAsync()
    {
        if (this.State.Status == ServiceStatus.RequestSleep || this.State.Status == ServiceStatus.RequestPause || this.State.Status == ServiceStatus.RequestFailed)
        {
            this.Logger.LogInformation("The service is stopping: '{Status}'", this.State.Status);
            this.State.Stop();
            this.Listener.Stop();
        }
        else if (this.State.Status == ServiceStatus.Running)
        {
            try
            {
                var topics = this.Options.Topics.Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (topics.Length != 0)
                {
                    this.Listener.Subscribe(topics);
                    ConsumeMessages();
                }
                else this.Listener.Stop();

                await RunHousekeepingAsync();
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Service had an unexpected failure.");
                this.State.RecordFailure();
                await this.SendErrorEmailAsync("Service had an Unexpected Failure", ex);
            }
        }
    }

    /// <summary>
    /// Adopt live events without a session, stop silent or overlong ones and delete expired media.
    /// The API being unavailable (e.g. while it restarts) is not a service failure: it is retried on
    /// the next loop, so an API outage does not stop the service.
    /// </summary>
    private async Task RunHousekeepingAsync()
    {
        try
        {
            await CheckSessionsAsync();
            await DeleteExpiredMediaAsync();
        }
        catch (HttpRequestException ex)
        {
            this.Logger.LogWarning("Live event housekeeping is waiting for the API: {message}", ex.Message);
        }
    }

    private void ConsumeMessages()
    {
        if (_consumer == null || _notRunning.Contains(_consumer.Status))
        {
            if (_cancelToken?.IsCancellationRequested == false) _cancelToken?.Cancel();
            _cancelToken = new CancellationTokenSource();
            _consumer = Task.Run(ListenerHandlerAsync, _cancelToken.Token);
        }
    }

    private async Task ListenerHandlerAsync()
    {
        while (this.State.Status == ServiceStatus.Running && _cancelToken?.IsCancellationRequested == false)
        {
            await this.Listener.ConsumeAsync(HandleMessageAsync, _cancelToken.Token);
        }
        this.Listener.Stop();
    }

    private void ListenerErrorHandler(object sender, ErrorEventArgs e)
    {
        if (_retries == 0) this.State.RecordFailure();
        if (e.GetException() is ConsumeException consume && consume.Error.IsFatal) this.Listener.Stop();
    }

    private void ListenerStopHandler(object sender, EventArgs e)
    {
        if (_consumer != null && !_notRunning.Contains(_consumer.Status) && _cancelToken != null && !_cancelToken.IsCancellationRequested)
            _cancelToken.Cancel();
    }

    private async Task HandleMessageAsync(ConsumeResult<string, LiveAudioRequestModel> result)
    {
        try
        {
            if (this.State.Status != ServiceStatus.Running)
            {
                this.Listener.Stop();
                this.State.Stop();
                return;
            }

            var message = result.Message.Value;
            switch (message.Type)
            {
                case LiveAudioMessageType.EventStarted:
                    await GetOrStartSessionAsync(message.LiveEventId);
                    break;
                case LiveAudioMessageType.EventStopped:
                    await StopSessionAsync(message.LiveEventId);
                    break;
                case LiveAudioMessageType.Segment:
                    var session = await GetOrStartSessionAsync(message.LiveEventId);
                    if (session != null) await session.AddSegmentAsync(message);
                    break;
            }

            this.Listener.Commit(result);
            this.State.ResetFailures();
            _retries = 0;
        }
        catch (Exception ex)
        {
            // A failure with one message must not stop live transcription; log it and move on.
            this.Logger.LogError(ex, "Failed to handle live audio message. Key: {key}", result.Message.Key);
            this.Listener.Commit(result);
        }
    }

    /// <summary>
    /// The session of a live event, started if the event is live and has none (e.g. after the service restarted).
    /// </summary>
    private async Task<LiveSession?> GetOrStartSessionAsync(int liveEventId)
    {
        if (_sessions.TryGetValue(liveEventId, out var existing)) return existing.IsStopped ? null : existing;
        await _sessionLock.WaitAsync();
        try
        {
            return await StartSessionAsync(liveEventId);
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private async Task<LiveSession?> StartSessionAsync(int liveEventId)
    {
        if (_sessions.TryGetValue(liveEventId, out var existing)) return existing.IsStopped ? null : existing;
        if (_finishing.ContainsKey(liveEventId)) return null;

        var liveEvent = await this.Api.GetLiveEventAsync(liveEventId);
        if (liveEvent == null || liveEvent.Status != LiveEventStatus.Live) return null;

        var language = String.IsNullOrWhiteSpace(liveEvent.Language) ? this.Options.DefaultLanguage : liveEvent.Language;
        var session = new LiveSession(liveEvent, language, this.Options, _store, this.Api, _recognizerFactory, this.Logger);
        await session.StartAsync();
        _sessions[liveEventId] = session;
        this.Logger.LogInformation("Live event {id} '{name}' transcription started", liveEvent.Id, liveEvent.Name);
        return session;
    }

    /// <summary>
    /// Stop the event's session and save its recording as content, in the background so audio from other events keeps flowing.
    /// </summary>
    private async Task StopSessionAsync(int liveEventId)
    {
        await _sessionLock.WaitAsync();
        try
        {
            await FinishSessionAsync(liveEventId);
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private async Task FinishSessionAsync(int liveEventId)
    {
        if (_finishing.ContainsKey(liveEventId)) return;
        if (!_sessions.TryRemove(liveEventId, out var session))
        {
            // The service restarted after the event stopped, or never saw it; continue from the saved state.
            var liveEvent = await this.Api.GetLiveEventAsync(liveEventId);
            if (liveEvent == null) return;
            session = new LiveSession(liveEvent, String.IsNullOrWhiteSpace(liveEvent.Language) ? this.Options.DefaultLanguage : liveEvent.Language, this.Options, _store, this.Api, _recognizerFactory, this.Logger);
            await session.StartAsync();
        }

        _finishing[liveEventId] = Task.Run(async () =>
        {
            try
            {
                await session.StopAsync();
                this.Logger.LogInformation("Live event {id} transcription stopped", liveEventId);
                if (this.Options.SaveContent)
                {
                    var liveEvent = await this.Api.GetLiveEventAsync(liveEventId);
                    if (liveEvent != null) await session.SaveContentAsync(liveEvent);
                }
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to finish live event {id}", liveEventId);
                await this.SendErrorEmailAsync($"Failed to finish live event {liveEventId}", ex);
            }
            finally
            {
                await session.DisposeAsync();
                _finishing.TryRemove(liveEventId, out _);
            }
        });
    }

    /// <summary>
    /// Stop events that have been silent, or live, for too long.
    /// </summary>
    private async Task CheckSessionsAsync()
    {
        // A live event the service has not heard from (it restarted, and the source is silent) still needs a session,
        // so that it is stopped when it stays silent.
        if (DateTime.UtcNow - _lastLiveCheckOn > TimeSpan.FromMinutes(1))
        {
            _lastLiveCheckOn = DateTime.UtcNow;
            foreach (var liveEvent in await this.Api.FindLiveEventsAsync())
            {
                if (!_sessions.ContainsKey(liveEvent.Id) && !_finishing.ContainsKey(liveEvent.Id))
                    await GetOrStartSessionAsync(liveEvent.Id);
            }
        }

        foreach (var session in _sessions.Values.Where(s => !s.IsStopped).ToArray())
        {
            string? reason = null;
            if (DateTime.UtcNow - session.LastAudioOn > TimeSpan.FromSeconds(this.Options.SilenceTimeoutSeconds))
                reason = this.Options.SilenceTimeoutSeconds >= 120
                    ? $"No audio for {this.Options.SilenceTimeoutSeconds / 60} minutes"
                    : $"No audio for {this.Options.SilenceTimeoutSeconds} seconds";
            else if (session.Event.StartedOn.HasValue && DateTime.UtcNow - session.Event.StartedOn.Value.ToUniversalTime() > TimeSpan.FromMinutes(this.Options.MaxDurationMinutes))
                reason = $"Live for the maximum of {this.Options.MaxDurationMinutes} minutes";
            if (reason == null) continue;

            this.Logger.LogInformation("Stopping live event {id}: {reason}", session.Event.Id, reason);
            // The API sends the stop message back on the live audio topic, which finishes the session in order.
            await this.Api.StopLiveEventAsync(session.Event.Id, reason);
        }
    }

    /// <summary>
    /// Delete the audio of ended events whose replay period is over.
    /// Failing to delete is reported and tried again an hour later, but it is not a service failure:
    /// old audio left in storage must never stop live transcription.
    /// </summary>
    private async Task DeleteExpiredMediaAsync()
    {
        if (!this.Options.DeleteExpiredMedia || DateTime.UtcNow - _lastRetentionOn < TimeSpan.FromHours(1)) return;
        _lastRetentionOn = DateTime.UtcNow;

        int[] eventIds;
        try
        {
            eventIds = (await _store.ListAsync(""))
                .Select(key => key.Split('/')[0])
                .Distinct()
                .Select(id => int.TryParse(id, out var value) ? value : 0)
                .Where(id => id > 0 && !_sessions.ContainsKey(id) && !_finishing.ContainsKey(id))
                .ToArray();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to list the audio of live events");
            await this.SendErrorEmailAsync("Failed to delete expired live audio", ex);
            return;
        }

        var failures = new List<Exception>();
        foreach (var eventId in eventIds)
        {
            var liveEvent = await this.Api.GetLiveEventAsync(eventId);
            var expired = liveEvent == null
                || (liveEvent.Status == LiveEventStatus.Ended && (liveEvent.ReplayUntil == null || liveEvent.ReplayUntil < DateTime.UtcNow))
                || liveEvent.Status == LiveEventStatus.Cancelled;
            if (!expired) continue;
            try
            {
                await _store.DeletePrefixAsync(LiveMediaKey.EventPrefix(eventId));
                this.Logger.LogInformation("Deleted the audio of live event {id}", eventId);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to delete the audio of live event {id}", eventId);
                failures.Add(ex);
            }
        }
        // One email for the whole run, however many events failed.
        if (failures.Count > 0)
            await this.SendErrorEmailAsync("Failed to delete expired live audio", failures[0], $"{failures.Count} live event(s) could not be deleted");
    }
    #endregion
}
