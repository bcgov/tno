using Microsoft.Extensions.Options;
using TNO.API.Config;
using TNO.API.Models.Live;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Kafka.SignalR;

namespace TNO.API.Areas.Helpers;

/// <summary>
/// LiveEventMessenger class, sends Live Events messages to Kafka and to browsers.
/// </summary>
public class LiveEventMessenger : ILiveEventMessenger
{
    #region Variables
    private readonly IKafkaMessenger _kafkaMessenger;
    private readonly ILiveKeywordGroupService _keywordGroupService;
    private readonly ILiveKeywordAlertService _alertService;
    private readonly KafkaOptions _kafkaOptions;
    private readonly KafkaHubConfig _kafkaHubOptions;
    private readonly ILogger<LiveEventMessenger> _logger;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveEventMessenger object, initializes with specified parameters.
    /// </summary>
    public LiveEventMessenger(
        IKafkaMessenger kafkaMessenger,
        ILiveKeywordGroupService keywordGroupService,
        ILiveKeywordAlertService alertService,
        IOptions<KafkaOptions> kafkaOptions,
        IOptions<KafkaHubConfig> kafkaHubOptions,
        ILogger<LiveEventMessenger> logger)
    {
        _kafkaMessenger = kafkaMessenger;
        _keywordGroupService = keywordGroupService;
        _alertService = alertService;
        _kafkaOptions = kafkaOptions.Value;
        _kafkaHubOptions = kafkaHubOptions.Value;
        _logger = logger;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Send event changed.
    /// </summary>
    /// <param name="liveEvent"></param>
    /// <param name="started"></param>
    /// <param name="stopped"></param>
    public async Task SendEventChangedAsync(LiveEvent liveEvent, bool started, bool stopped)
    {
        if (started || stopped)
        {
            var type = started ? LiveAudioMessageType.EventStarted : LiveAudioMessageType.EventStopped;
            var message = new LiveAudioRequestModel(type, liveEvent.LiveSourceId, liveEvent.Id);
            // Keyed by source, so the message is ordered with the source's audio segments.
            var result = await _kafkaMessenger.SendMessageAsync(_kafkaOptions.LiveAudioTopic, $"{liveEvent.LiveSourceId}", message);
            if (result == null) throw new InvalidOperationException("Failed to send the live audio control message to Kafka");
        }
        await _kafkaMessenger.SendMessageAsync(_kafkaHubOptions.HubTopic,
            new KafkaHubMessage(HubEvent.SendAll, new KafkaInvocationMessage(MessageTarget.LiveEventUpdated, new[] { new LiveEventModel(liveEvent) })));
    }

    /// <summary>
    /// Send transcript.
    /// </summary>
    /// <param name="transcript"></param>
    public async Task SendTranscriptAsync(LiveTranscriptModel transcript)
    {
        await _kafkaMessenger.SendMessageAsync(_kafkaHubOptions.HubTopic,
            new KafkaHubMessage(HubEvent.SendGroup, ILiveEventMessenger.RoomName(transcript.LiveEventId), new KafkaInvocationMessage(MessageTarget.LiveTranscript, new[] { transcript })));
    }

    /// <summary>
    /// Send interim.
    /// </summary>
    /// <param name="transcript"></param>
    public async Task SendInterimAsync(LiveTranscriptModel transcript)
    {
        transcript.IsInterim = true;
        await _kafkaMessenger.SendMessageAsync(_kafkaHubOptions.HubTopic,
            new KafkaHubMessage(HubEvent.SendGroup, ILiveEventMessenger.RoomName(transcript.LiveEventId), new KafkaInvocationMessage(MessageTarget.LiveTranscriptInterim, new[] { transcript })));
    }

    /// <summary>
    /// Send alert.
    /// </summary>
    /// <param name="alert"></param>
    public async Task SendAlertAsync(LiveKeywordAlert alert)
    {
        var result = await _kafkaMessenger.SendMessageAsync(_kafkaOptions.NotificationTopic, $"live-keyword-alert-{alert.Id}",
            new NotificationRequestModel(NotificationDestination.NotificationService, new { })
            {
                LiveKeywordAlertId = alert.Id,
            });
        if (result == null) _logger.LogError("Failed to request the notification for live keyword alert {id}", alert.Id);

        var details = _alertService.FindWithDetails(alert.Id);
        var group = _keywordGroupService.FindWithSubscribers(alert.LiveKeywordGroupId);
        if (details == null || group == null) return;
        var usernames = group.Notification?.SubscribersManyToMany
            .Where(s => s.IsSubscribed && s.User != null)
            .Select(s => s.User!.Username)
            .Distinct()
            .ToArray() ?? Array.Empty<string>();
        if (usernames.Length > 0)
            await _kafkaMessenger.SendMessageAsync(_kafkaHubOptions.HubTopic,
                new KafkaHubMessage(HubEvent.SendUsers, usernames, new KafkaInvocationMessage(MessageTarget.LiveKeywordAlert, new[] { new LiveKeywordAlertModel(details) })));
    }
    #endregion
}
