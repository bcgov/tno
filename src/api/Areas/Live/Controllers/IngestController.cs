using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Helpers;
using TNO.API.Config;
using TNO.Core.Live;
using TNO.Core.Storage.Live;
using TNO.DAL.Services;
using TNO.Kafka;
using TNO.Kafka.Models;

namespace TNO.API.Areas.Live.Controllers;

/// <summary>
/// IngestController class, receives live audio from capture devices (FFmpeg's HLS muxer with -method PUT).
/// Devices authenticate with their ingest key in the X-Live-Ingest-Key header, not with Keycloak.
/// Segments are only stored, and passed to the live-transcription service, while the source's event is live.
/// </summary>
[AllowAnonymous]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/live/ingest")]
[Route("api/live/ingest")]
[Route("v{version:apiVersion}/live/ingest")]
[Route("live/ingest")]
[ApiExplorerSettings(IgnoreApi = false)]
public class IngestController : ControllerBase
{
    #region Variables
    private readonly ILiveSourceService _sourceService;
    private readonly ILiveEventService _eventService;
    private readonly ILiveMediaStore _store;
    private readonly IKafkaMessenger _kafkaMessenger;
    private readonly LiveIngestState _state;
    private readonly KafkaOptions _kafkaOptions;
    private readonly LiveEventOptions _options;
    private readonly ILogger<IngestController> _logger;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a IngestController object, initializes with specified parameters.
    /// </summary>
    public IngestController(
        ILiveSourceService sourceService,
        ILiveEventService eventService,
        ILiveMediaStore store,
        IKafkaMessenger kafkaMessenger,
        LiveIngestState state,
        IOptions<KafkaOptions> kafkaOptions,
        IOptions<LiveEventOptions> options,
        ILogger<IngestController> logger)
    {
        _sourceService = sourceService;
        _eventService = eventService;
        _store = store;
        _kafkaMessenger = kafkaMessenger;
        _state = state;
        _kafkaOptions = kafkaOptions.Value;
        _options = options.Value;
        _logger = logger;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// Receive an audio segment (MPEG-TS) from a capture device.
    /// Returns 200 once the segment is stored and queued, 202 when the source has no live event (the audio is discarded).
    /// </summary>
    /// <param name="sequence">The segment number FFmpeg assigns.</param>
    /// <returns></returns>
    [HttpPut("segments/{sequence:long}.ts")]
    [HttpPost("segments/{sequence:long}.ts")]
    [DisableRequestSizeLimit]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.Accepted)]
    [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
    [SwaggerOperation(Tags = new[] { "Live Ingest" })]
    public async Task<IActionResult> PutSegmentAsync(long sequence)
    {
        var source = Authenticate();
        if (source == null) return Unauthorized();
        if (!_state.TryCountUpload(source.Id, _options.MaxSegmentsPerMinute)) return StatusCode((int)HttpStatusCode.TooManyRequests);
        if (Request.ContentLength > _options.MaxSegmentBytes) return StatusCode((int)HttpStatusCode.RequestEntityTooLarge);

        // Read the body, bounded, before deciding what to do with it so the device's connection is drained.
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await Request.Body.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > _options.MaxSegmentBytes) return StatusCode((int)HttpStatusCode.RequestEntityTooLarge);
            buffer.Write(chunk, 0, read);
        }

        var receivedOn = DateTime.UtcNow;
        if (_state.ShouldRecordAudio(source.Id, TimeSpan.FromSeconds(_options.LastAudioUpdateSeconds)))
            await _sourceService.UpdateLastAudioOnAsync(source.Id, receivedOn);

        if (!_state.TryGetEvent(source.Id, out var liveEventId))
        {
            liveEventId = _eventService.FindLiveForSource(source.Id)?.Id;
            _state.SetEvent(source.Id, liveEventId, TimeSpan.FromSeconds(_options.LiveEventCacheSeconds));
        }
        if (liveEventId == null || buffer.Length == 0) return Accepted();

        var key = LiveMediaKey.Segment(liveEventId.Value, sequence);
        buffer.Position = 0;
        await _store.PutAsync(key, buffer, "video/mp2t");

        var message = new LiveAudioRequestModel(LiveAudioMessageType.Segment, source.Id, liveEventId.Value)
        {
            Sequence = sequence,
            ObjectKey = key,
            ReceivedOn = receivedOn,
        };
        var result = await _kafkaMessenger.SendMessageAsync(_kafkaOptions.LiveAudioTopic, $"{source.Id}", message);
        if (result == null)
        {
            _logger.LogError("Failed to queue live audio segment {key}", key);
            return StatusCode((int)HttpStatusCode.ServiceUnavailable);
        }
        return Ok();
    }

    /// <summary>
    /// Accept the playlist a capture device's HLS muxer writes. It is ignored; the live-transcription service writes the playlist browsers use.
    /// </summary>
    /// <returns></returns>
    [HttpPut("{name}.m3u8")]
    [HttpPost("{name}.m3u8")]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
    [SwaggerOperation(Tags = new[] { "Live Ingest" })]
    public async Task<IActionResult> PutPlaylistAsync(string name)
    {
        var source = Authenticate();
        if (source == null) return Unauthorized();
        await Request.Body.CopyToAsync(Stream.Null);
        return NoContent();
    }

    /// <summary>
    /// Accept segment deletes from a capture device's HLS muxer. They are ignored.
    /// </summary>
    [HttpDelete("segments/{sequence:long}.ts")]
    [ProducesResponseType((int)HttpStatusCode.NoContent)]
    [SwaggerOperation(Tags = new[] { "Live Ingest" })]
    public IActionResult DeleteSegment(long sequence)
    {
        var source = Authenticate();
        if (source == null) return Unauthorized();
        return NoContent();
    }
    #endregion

    #region Methods
    private Entities.LiveSource? Authenticate()
    {
        var key = Request.Headers[LiveIngestKey.HeaderName].FirstOrDefault();
        if (String.IsNullOrWhiteSpace(key)) return null;
        var source = _sourceService.FindByIngestKeyHash(LiveIngestKey.Hash(key));
        if (source == null) _logger.LogWarning("Live ingest rejected an unknown key from {ip}", HttpContext.Connection.RemoteIpAddress);
        return source;
    }
    #endregion
}
