using AwesomeAssertions;
using TNO.Services.Live;

namespace TNO.Test.Services.Live;

/// <summary>
/// HlsPlaylistBuilder: the live window, discontinuities where the device's numbering jumps, and the replay playlist.
/// </summary>
public class HlsPlaylistBuilderTest
{
    private static readonly DateTime Start = new(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc);

    private static List<LiveSegment> Segments(params long[] sequences)
        => sequences.Select((s, i) => new LiveSegment(s, 2000, Start.AddSeconds(2 * (i + 1)))).ToList();

    [Fact]
    public void BuildLive_ContainsOnlyTheWindow()
    {
        var playlist = HlsPlaylistBuilder.BuildLive(Segments(100, 101, 102, 103, 104), 3);

        playlist.Should().Contain("#EXT-X-MEDIA-SEQUENCE:2");
        playlist.Should().NotContain("100.ts").And.NotContain("101.ts");
        playlist.Should().Contain("102.ts").And.Contain("103.ts").And.Contain("104.ts");
        playlist.Should().NotContain("#EXT-X-ENDLIST");
        playlist.Should().Contain("#EXT-X-PROGRAM-DATE-TIME:2026-11-28T18:00:04.000Z");
    }

    [Fact]
    public void BuildLive_MarksAGapAsADiscontinuity()
    {
        var playlist = HlsPlaylistBuilder.BuildLive(Segments(100, 101, 500, 501), 10);

        var lines = playlist.Split('\n');
        Array.IndexOf(lines, "#EXT-X-DISCONTINUITY").Should().BeLessThan(Array.IndexOf(lines, "500.ts"));
        playlist.Split("#EXT-X-DISCONTINUITY\n").Length.Should().Be(2);
    }

    [Fact]
    public void BuildLive_CountsDiscontinuitiesThatLeftTheWindow()
    {
        var playlist = HlsPlaylistBuilder.BuildLive(Segments(100, 500, 501, 502), 2);

        playlist.Should().Contain("#EXT-X-DISCONTINUITY-SEQUENCE:1");
    }

    [Fact]
    public void BuildReplay_IsACompleteVodPlaylist()
    {
        var playlist = HlsPlaylistBuilder.BuildReplay(Segments(100, 101, 102));

        playlist.Should().Contain("#EXT-X-PLAYLIST-TYPE:VOD");
        playlist.Should().Contain("#EXT-X-MEDIA-SEQUENCE:0");
        playlist.Should().Contain("100.ts").And.Contain("102.ts");
        playlist.Should().EndWith("#EXT-X-ENDLIST\n");
    }
}
