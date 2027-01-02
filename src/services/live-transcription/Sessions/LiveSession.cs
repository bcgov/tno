using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TNO.API.Models.Live;
using TNO.Core.Processes;
using TNO.Core.Storage.Live;
using TNO.Entities;
using TNO.Kafka.Models;
using TNO.Services;
using TNO.Services.Live;
using TNO.Services.LiveTranscription.Config;
using TNO.Services.LiveTranscription.Recognition;

namespace TNO.Services.LiveTranscription.Sessions;

/// <summary>
/// LiveSession class, transcribes one live event: each audio segment is decoded to PCM and pushed to the speech
/// recognizer, the playlists are rewritten, and recognized text is posted to the API in order.
/// </summary>
public class LiveSession : IAsyncDisposable
{
    #region Variables
    private const int PcmBytesPerMs = 32; // 16 kHz, 16-bit, mono
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly LiveTranscriptionOptions _options;
    private readonly ILiveMediaStore _store;
    private readonly IApiService _api;
    private readonly LiveSpeechRecognizerFactory _recognizerFactory;
    private readonly ILogger _logger;
    private readonly LiveSessionState _state = new();
    private readonly Channel<Func<Task>> _outbox = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private AudioTimeline _timeline = new();
    private ILiveSpeechRecognizer? _recognizer;
    private Task? _outboxWorker;
    private DateTime _lastInterimOn = DateTime.MinValue;
    private bool _restartRecognizer;
    #endregion

    #region Properties
    /// <summary>
    /// get - The live event.
    /// </summary>
    public LiveEventModel Event { get; private set; }

    /// <summary>
    /// get - When the last segment arrived (or the session started).
    /// </summary>
    public DateTime LastAudioOn { get; private set; } = DateTime.UtcNow;

    /// <summary>
    /// get - Whether the session has been stopped.
    /// </summary>
    public bool IsStopped { get; private set; }
    #endregion

    #region Constructors
    public LiveSession(LiveEventModel liveEvent, string language, LiveTranscriptionOptions options, ILiveMediaStore store, IApiService api, LiveSpeechRecognizerFactory recognizerFactory, ILogger logger)
    {
        this.Event = liveEvent;
        this.Language = language;
        _options = options;
        _store = store;
        _api = api;
        _recognizerFactory = recognizerFactory;
        _logger = logger;
    }
    #endregion

    /// <summary>
    /// get - The language spoken.
    /// </summary>
    public string Language { get; }

    #region Methods
    /// <summary>
    /// Start the session: restore the segments a previous run saved, and start the recognizer.
    /// </summary>
    public async Task StartAsync()
    {
        var saved = await _store.GetAsync(StateKey);
        if (saved != null)
        {
            await using (saved)
            {
                var state = await JsonSerializer.DeserializeAsync<LiveSessionState>(saved, _json);
                if (state != null) _state.Segments.AddRange(state.Segments);
            }
            _logger.LogInformation("Live event {id} resumed with {count} segments", this.Event.Id, _state.Segments.Count);
        }
        _outboxWorker = Task.Run(SendOutboxAsync);
        await StartRecognizerAsync();
    }

    private async Task StartRecognizerAsync()
    {
        _timeline = new AudioTimeline();
        _recognizer = _recognizerFactory.Create(this.Language);
        _recognizer.Recognizing += OnRecognizingAsync;
        _recognizer.Recognized += OnRecognizedAsync;
        _recognizer.Failed += reason =>
        {
            // Restart on the next segment; recognition errors (e.g. a dropped connection) must not stop the service.
            _restartRecognizer = true;
            return Task.CompletedTask;
        };
        await _recognizer.StartAsync();
        _restartRecognizer = false;
    }

    /// <summary>
    /// Add an audio segment: decode it, push it to the recognizer (unless it is too old) and update the playlist.
    /// </summary>
    /// <param name="message"></param>
    public async Task AddSegmentAsync(LiveAudioRequestModel message)
    {
        if (this.IsStopped) return;
        if (_state.Segments.Any(s => s.Sequence == message.Sequence)) return; // redelivered

        var stream = await _store.GetAsync(message.ObjectKey);
        if (stream == null)
        {
            _logger.LogWarning("Live segment {key} is missing", message.ObjectKey);
            return;
        }
        byte[] segment;
        await using (stream)
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            segment = buffer.ToArray();
        }

        byte[] pcm;
        try
        {
            var result = await ProcessRunner.RunAsync(_options.FFmpegPath,
                new[] { "-hide_banner", "-loglevel", "error", "-f", "mpegts", "-i", "pipe:0", "-ac", "1", "-ar", "16000", "-f", "s16le", "pipe:1" },
                new ProcessRunOptions { Timeout = _options.GetSegmentDecodeTimeout(), Input = segment });
            if (result.ExitCode != 0)
                throw new InvalidOperationException($"{_options.FFmpegPath} exited with {result.ExitCode}: {result.StandardError.Trim()}");
            pcm = result.StandardOutput;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Live segment {key} could not be decoded", message.ObjectKey);
            return;
        }

        var durationMs = pcm.Length / PcmBytesPerMs;
        var receivedOn = message.ReceivedOn.ToUniversalTime();
        _state.Segments.Add(new LiveSegment(message.Sequence, durationMs, receivedOn));
        this.LastAudioOn = DateTime.UtcNow;
        await SavePlaylistAsync(false);

        if (DateTime.UtcNow - receivedOn > TimeSpan.FromSeconds(_options.MaxLagSeconds))
        {
            _logger.LogWarning("Live segment {key} is {seconds:0}s old and is not transcribed", message.ObjectKey, (DateTime.UtcNow - receivedOn).TotalSeconds);
            return;
        }

        if (_restartRecognizer || _recognizer == null)
        {
            _logger.LogWarning("Restarting the speech recognizer for live event {id}", this.Event.Id);
            if (_recognizer != null) await _recognizer.DisposeAsync();
            await StartRecognizerAsync();
        }
        _timeline.Add(receivedOn.AddMilliseconds(-durationMs), durationMs);
        _recognizer!.Write(pcm, pcm.Length);
    }

    private Task OnRecognizingAsync(RecognizedSpeech speech)
    {
        if (DateTime.UtcNow - _lastInterimOn < TimeSpan.FromMilliseconds(_options.InterimIntervalMs)) return Task.CompletedTask;
        _lastInterimOn = DateTime.UtcNow;
        var model = ToModel(speech);
        _outbox.Writer.TryWrite(() => _api.SendLiveInterimAsync(this.Event.Id, model));
        return Task.CompletedTask;
    }

    private Task OnRecognizedAsync(RecognizedSpeech speech)
    {
        var model = ToModel(speech);
        _outbox.Writer.TryWrite(async () => await _api.AddLiveTranscriptAsync(this.Event.Id, model));
        return Task.CompletedTask;
    }

    private LiveTranscriptModel ToModel(RecognizedSpeech speech)
    {
        var startedOn = _timeline.ToWallClock(speech.OffsetMs);
        return new LiveTranscriptModel()
        {
            LiveEventId = this.Event.Id,
            StartedOn = startedOn,
            OffsetMs = this.Event.StartedOn.HasValue ? (long)Math.Max(0, (startedOn - this.Event.StartedOn.Value.ToUniversalTime()).TotalMilliseconds) : speech.OffsetMs,
            DurationMs = speech.DurationMs,
            Text = speech.Text.Trim(),
            Confidence = speech.Confidence,
        };
    }

    /// <summary>
    /// Send recognized text to the API in the order it was recognized.
    /// </summary>
    private async Task SendOutboxAsync()
    {
        await foreach (var send in _outbox.Reader.ReadAllAsync())
        {
            try
            {
                await send();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send live transcript for event {id}", this.Event.Id);
            }
        }
    }

    private string StateKey => $"{this.Event.Id}/state.json";

    private async Task SavePlaylistAsync(bool ended)
    {
        var live = HlsPlaylistBuilder.BuildLive(_state.Segments, _options.PlaylistWindowSize, ended);
        await _store.PutAsync(LiveMediaKey.LivePlaylist(this.Event.Id), new MemoryStream(Encoding.UTF8.GetBytes(live)), "application/vnd.apple.mpegurl");
        await _store.PutAsync(StateKey, new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(_state, _json)), "application/json");
        if (ended)
        {
            var replay = HlsPlaylistBuilder.BuildReplay(_state.Segments);
            await _store.PutAsync(LiveMediaKey.ReplayPlaylist(this.Event.Id), new MemoryStream(Encoding.UTF8.GetBytes(replay)), "application/vnd.apple.mpegurl");
        }
    }

    /// <summary>
    /// Stop the session: finish recognizing the audio received, send the remaining text, and close the playlists.
    /// </summary>
    public async Task StopAsync()
    {
        if (this.IsStopped) return;
        this.IsStopped = true;
        if (_recognizer != null)
        {
            try
            {
                await _recognizer.StopAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to stop the speech recognizer for live event {id}", this.Event.Id);
            }
        }
        _outbox.Writer.TryComplete();
        if (_outboxWorker != null) await _outboxWorker;
        await SavePlaylistAsync(true);
    }

    /// <summary>
    /// Save the event's recording and transcript as content (once), with the source, media type and license the editor chose.
    /// </summary>
    /// <param name="liveEvent">The event as it is now.</param>
    public async Task SaveContentAsync(LiveEventModel liveEvent)
    {
        this.Event = liveEvent;
        if (liveEvent.ContentId.HasValue || _state.Segments.Count == 0) return;
        if (!liveEvent.SaveAsContent)
        {
            _logger.LogInformation("Live event {id} is not saved as content, the editor turned it off", liveEvent.Id);
            return;
        }
        if (liveEvent.SourceId == null || liveEvent.MediaTypeId == null || liveEvent.LicenseId == null)
        {
            _logger.LogWarning("Live event {id} has no source, media type or license; its recording is not saved as content", liveEvent.Id);
            return;
        }

        var uid = $"live-event-{liveEvent.Id}";
        var content = await _api.FindContentByUidAsync(uid, liveEvent.SourceCode);
        if (content == null)
        {
            var transcript = await _api.GetLiveTranscriptsAsync(liveEvent.Id);
            var body = String.Join("\n\n", transcript.Select(t => t.Text));
            content = await _api.AddContentAsync(new API.Areas.Services.Models.Content.ContentModel()
            {
                Uid = uid,
                ContentType = ContentType.AudioVideo,
                Status = Enum.TryParse<ContentStatus>(_options.ContentStatus, true, out var status) ? status : ContentStatus.Draft,
                SourceId = liveEvent.SourceId,
                OtherSource = liveEvent.SourceCode ?? "",
                MediaTypeId = liveEvent.MediaTypeId.Value,
                LicenseId = liveEvent.LicenseId.Value,
                Headline = liveEvent.Name,
                Summary = liveEvent.Description,
                Body = body,
                IsApproved = !String.IsNullOrWhiteSpace(body),
                PublishedOn = liveEvent.StartedOn ?? DateTime.UtcNow,
            }) ?? throw new InvalidOperationException($"Failed to add content for live event {liveEvent.Id}");
        }

        if (!content.FileReferences.Any())
        {
            var file = await BuildRecordingAsync(liveEvent.Id);
            if (file != null)
            {
                await using var recording = File.OpenRead(file);
                content = await _api.UploadFileAsync(content.Id, content.Version ?? 0, recording, $"{uid}.m4a") ?? content;
                File.Delete(file);
            }
        }
        await _api.UpdateLiveEventContentAsync(liveEvent.Id, content.Id);
        _logger.LogInformation("Live event {id} saved as content {contentId}", liveEvent.Id, content.Id);
    }

    /// <summary>
    /// Join the event's segments and encode them as one AAC (m4a) file.
    /// </summary>
    private async Task<string?> BuildRecordingAsync(int eventId)
    {
        Directory.CreateDirectory(_options.TempPath);
        var joined = Path.Combine(_options.TempPath, $"{eventId}-{Guid.NewGuid():N}.ts");
        var output = Path.ChangeExtension(joined, ".m4a");
        await using (var file = File.Create(joined))
        {
            foreach (var segment in _state.Segments)
            {
                var stream = await _store.GetAsync(LiveMediaKey.Segment(eventId, segment.Sequence));
                if (stream == null) continue;
                await using (stream) await stream.CopyToAsync(file);
            }
        }
        try
        {
            var result = await ProcessRunner.RunAsync(_options.FFmpegPath,
                new[] { "-hide_banner", "-loglevel", "error", "-y", "-fflags", "+genpts+igndts", "-i", joined, "-vn", "-ac", "1", "-c:a", "aac", "-b:a", "64k", output },
                new ProcessRunOptions { Timeout = _options.GetRecordingTimeout() });
            if (result.ExitCode != 0)
                throw new InvalidOperationException($"{_options.FFmpegPath} exited with {result.ExitCode}: {result.StandardError.Trim()}");
            return output;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to build the recording of live event {id}", eventId);
            return null;
        }
        finally
        {
            File.Delete(joined);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _outbox.Writer.TryComplete();
        if (_recognizer != null) await _recognizer.DisposeAsync();
        GC.SuppressFinalize(this);
    }
    #endregion
}
