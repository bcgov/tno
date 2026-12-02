namespace TNO.API.Config;

/// <summary>
/// LiveEventOptions class, configures Live Events in the API.
/// </summary>
public class LiveEventOptions
{
    /// <summary>
    /// get/set - How many days an ended event can be replayed on the Live Events page.
    /// </summary>
    public int ReplayDays { get; set; } = 7;

    /// <summary>
    /// get/set - The largest audio segment a capture device may upload, in bytes.
    /// </summary>
    public long MaxSegmentBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>
    /// get/set - The most segments a capture device may upload per minute.
    /// </summary>
    public int MaxSegmentsPerMinute { get; set; } = 120;

    /// <summary>
    /// get/set - How many seconds a pod caches which event a source is streaming to.
    /// </summary>
    public int LiveEventCacheSeconds { get; set; } = 5;

    /// <summary>
    /// get/set - How many seconds between updates of a source's last audio time.
    /// </summary>
    public int LastAudioUpdateSeconds { get; set; } = 30;

    /// <summary>
    /// get/set - How many transcript lines before the matching line are included in an alert's excerpt.
    /// </summary>
    public int ExcerptLines { get; set; } = 2;
}
