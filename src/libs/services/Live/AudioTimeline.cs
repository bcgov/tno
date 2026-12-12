namespace TNO.Services.Live;

/// <summary>
/// AudioTimeline class, maps a position in a live event's continuous decoded audio (what the speech recognizer
/// reports offsets in) to the wall-clock time it was spoken. Each segment adds an anchor; gaps in the audio
/// (the device was offline) therefore do not shift later times.
/// </summary>
public class AudioTimeline
{
    private readonly List<(long OffsetMs, DateTime StartedOn)> _anchors = new();
    private readonly object _lock = new();

    /// <summary>
    /// get - The audio added so far, in milliseconds.
    /// </summary>
    public long DurationMs { get; private set; }

    /// <summary>
    /// Add a segment of audio that started at 'startedOn' and lasts 'durationMs'.
    /// </summary>
    /// <param name="startedOn"></param>
    /// <param name="durationMs"></param>
    public void Add(DateTime startedOn, long durationMs)
    {
        lock (_lock)
        {
            _anchors.Add((this.DurationMs, startedOn.ToUniversalTime()));
            this.DurationMs += Math.Max(0, durationMs);
        }
    }

    /// <summary>
    /// The wall-clock time of the audio at 'offsetMs'.
    /// </summary>
    /// <param name="offsetMs"></param>
    /// <returns></returns>
    public DateTime ToWallClock(long offsetMs)
    {
        lock (_lock)
        {
            if (_anchors.Count == 0) return DateTime.UtcNow;
            var anchor = _anchors[0];
            // Anchors are in order; find the last one at or before the offset.
            var low = 0;
            var high = _anchors.Count - 1;
            while (low <= high)
            {
                var mid = (low + high) / 2;
                if (_anchors[mid].OffsetMs <= offsetMs)
                {
                    anchor = _anchors[mid];
                    low = mid + 1;
                }
                else high = mid - 1;
            }
            return anchor.StartedOn.AddMilliseconds(Math.Max(0, offsetMs - anchor.OffsetMs));
        }
    }
}
