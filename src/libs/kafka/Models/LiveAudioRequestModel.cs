namespace TNO.Kafka.Models;

/// <summary>
/// LiveAudioMessageType enum, the kinds of message on the live audio topic.
/// </summary>
public enum LiveAudioMessageType
{
    /// <summary>
    /// An audio segment was stored.
    /// </summary>
    Segment = 0,

    /// <summary>
    /// An editor started the event.
    /// </summary>
    EventStarted = 1,

    /// <summary>
    /// The event was stopped.
    /// </summary>
    EventStopped = 2,
}

/// <summary>
/// LiveAudioRequestModel class, a message on the live audio topic. Messages are keyed by live source, so a
/// source's segments and its start/stop messages are processed in order.
/// </summary>
public class LiveAudioRequestModel
{
    #region Properties
    public LiveAudioMessageType Type { get; set; }

    public int LiveSourceId { get; set; }

    public int LiveEventId { get; set; }

    /// <summary>
    /// get/set - The segment's sequence number, as sent by the capture device.
    /// </summary>
    public long Sequence { get; set; }

    /// <summary>
    /// get/set - The key of the stored segment (ILiveMediaStore).
    /// </summary>
    public string ObjectKey { get; set; } = "";

    /// <summary>
    /// get/set - When the API received the segment or the request.
    /// </summary>
    public DateTime ReceivedOn { get; set; }
    #endregion

    #region Constructors
    public LiveAudioRequestModel() { }

    public LiveAudioRequestModel(LiveAudioMessageType type, int liveSourceId, int liveEventId)
    {
        this.Type = type;
        this.LiveSourceId = liveSourceId;
        this.LiveEventId = liveEventId;
        this.ReceivedOn = DateTime.UtcNow;
    }
    #endregion
}
