using System.Collections.Concurrent;

namespace TNO.API.Areas.Helpers;

/// <summary>
/// LiveIngestState class, per-pod state for live audio ingest: which event a source streams to (cached briefly),
/// when its last audio time was recorded, and its upload rate. Losing it (pod restart) only costs a database read.
/// </summary>
public class LiveIngestState
{
    private record CachedEvent(int? LiveEventId, DateTime ExpiresOn);

    private readonly ConcurrentDictionary<int, CachedEvent> _events = new();
    private readonly ConcurrentDictionary<int, DateTime> _lastAudioRecorded = new();
    private readonly ConcurrentDictionary<int, (long Minute, int Count)> _rate = new();

    /// <summary>
    /// The cached live event of the source, or null when it is not cached.
    /// </summary>
    public bool TryGetEvent(int liveSourceId, out int? liveEventId)
    {
        liveEventId = null;
        if (_events.TryGetValue(liveSourceId, out var cached) && cached.ExpiresOn > DateTime.UtcNow)
        {
            liveEventId = cached.LiveEventId;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Set event.
    /// </summary>
    /// <param name="liveSourceId"></param>
    /// <param name="liveEventId"></param>
    /// <param name="duration"></param>
    public void SetEvent(int liveSourceId, int? liveEventId, TimeSpan duration)
    {
        _events[liveSourceId] = new CachedEvent(liveEventId, DateTime.UtcNow.Add(duration));
    }

    /// <summary>
    /// Clear event.
    /// </summary>
    /// <param name="liveSourceId"></param>
    public void ClearEvent(int liveSourceId)
    {
        _events.TryRemove(liveSourceId, out _);
    }

    /// <summary>
    /// Whether the source's last audio time is due to be recorded again.
    /// </summary>
    public bool ShouldRecordAudio(int liveSourceId, TimeSpan interval)
    {
        var now = DateTime.UtcNow;
        if (_lastAudioRecorded.TryGetValue(liveSourceId, out var last) && now - last < interval) return false;
        _lastAudioRecorded[liveSourceId] = now;
        return true;
    }

    /// <summary>
    /// Count an upload; false when the source exceeded its uploads for the current minute.
    /// </summary>
    public bool TryCountUpload(int liveSourceId, int maxPerMinute)
    {
        var minute = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
        var entry = _rate.AddOrUpdate(liveSourceId, (minute, 1), (_, e) => e.Minute == minute ? (minute, e.Count + 1) : (minute, 1));
        return entry.Count <= maxPerMinute;
    }
}
