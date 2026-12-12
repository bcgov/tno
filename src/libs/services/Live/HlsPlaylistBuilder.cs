using System.Globalization;
using System.Text;

namespace TNO.Services.Live;

/// <summary>
/// HlsPlaylistBuilder static class, writes HLS media playlists for a live event's audio segments.
/// Segment URIs are '{sequence}.ts', relative to the playlist.
/// A gap in the capture device's sequence numbers (it restarted, or segments were lost) is marked with a discontinuity.
/// </summary>
public static class HlsPlaylistBuilder
{
    /// <summary>
    /// The playlist browsers poll while the event is live: the last 'windowSize' segments.
    /// </summary>
    /// <param name="segments">Every segment of the event, in order.</param>
    /// <param name="windowSize"></param>
    /// <param name="ended">Whether the event has ended (adds EXT-X-ENDLIST).</param>
    /// <returns></returns>
    public static string BuildLive(IReadOnlyList<LiveSegment> segments, int windowSize, bool ended = false)
    {
        var start = Math.Max(0, segments.Count - Math.Max(1, windowSize));
        return Build(segments, start, ended ? "" : null, ended);
    }

    /// <summary>
    /// The playlist of the whole event, for replay once it has ended.
    /// </summary>
    /// <param name="segments">Every segment of the event, in order.</param>
    /// <returns></returns>
    public static string BuildReplay(IReadOnlyList<LiveSegment> segments)
    {
        return Build(segments, 0, "VOD", true);
    }

    /// <summary>
    /// Whether a discontinuity precedes the segment at 'index'.
    /// </summary>
    public static bool IsDiscontinuity(IReadOnlyList<LiveSegment> segments, int index)
    {
        return index > 0 && segments[index].Sequence != segments[index - 1].Sequence + 1;
    }

    private static string Build(IReadOnlyList<LiveSegment> segments, int start, string? playlistType, bool ended)
    {
        var window = segments.Skip(start).ToArray();
        var targetDuration = window.Length == 0 ? 2 : (int)Math.Ceiling(window.Max(s => s.DurationMs) / 1000d);
        // Discontinuities that already left the window are counted so players keep their timelines aligned.
        var discontinuitySequence = 0;
        for (var i = 1; i <= start && i < segments.Count; i++)
            if (IsDiscontinuity(segments, i)) discontinuitySequence++;

        var builder = new StringBuilder();
        builder.Append("#EXTM3U\n");
        builder.Append("#EXT-X-VERSION:3\n");
        builder.Append(CultureInfo.InvariantCulture, $"#EXT-X-TARGETDURATION:{Math.Max(1, targetDuration)}\n");
        builder.Append(CultureInfo.InvariantCulture, $"#EXT-X-MEDIA-SEQUENCE:{start}\n");
        if (discontinuitySequence > 0) builder.Append(CultureInfo.InvariantCulture, $"#EXT-X-DISCONTINUITY-SEQUENCE:{discontinuitySequence}\n");
        if (!String.IsNullOrEmpty(playlistType)) builder.Append(CultureInfo.InvariantCulture, $"#EXT-X-PLAYLIST-TYPE:{playlistType}\n");

        for (var i = start; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (i > start && IsDiscontinuity(segments, i)) builder.Append("#EXT-X-DISCONTINUITY\n");
            if (i == start || IsDiscontinuity(segments, i))
                builder.Append(CultureInfo.InvariantCulture, $"#EXT-X-PROGRAM-DATE-TIME:{StartOf(segment):yyyy-MM-ddTHH:mm:ss.fffZ}\n");
            builder.Append(CultureInfo.InvariantCulture, $"#EXTINF:{segment.DurationMs / 1000d:0.000},\n");
            builder.Append(CultureInfo.InvariantCulture, $"{segment.Sequence}.ts\n");
        }
        if (ended) builder.Append("#EXT-X-ENDLIST\n");
        return builder.ToString();
    }

    /// <summary>
    /// When the segment's audio started: it was received once it was complete.
    /// </summary>
    private static DateTime StartOf(LiveSegment segment)
    {
        return segment.ReceivedOn.ToUniversalTime().AddMilliseconds(-segment.DurationMs);
    }
}
