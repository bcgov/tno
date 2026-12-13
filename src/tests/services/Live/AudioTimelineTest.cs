using AwesomeAssertions;
using TNO.Services.Live;

namespace TNO.Test.Services.Live;

/// <summary>
/// AudioTimeline: recognizer offsets map to when the audio was spoken, across gaps in the stream.
/// </summary>
public class AudioTimelineTest
{
    private static readonly DateTime Start = new(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ToWallClock_WithinASegment()
    {
        var timeline = new AudioTimeline();
        timeline.Add(Start, 2000);
        timeline.Add(Start.AddSeconds(2), 2000);

        timeline.ToWallClock(2500).Should().Be(Start.AddMilliseconds(2500));
        timeline.DurationMs.Should().Be(4000);
    }

    [Fact]
    public void ToWallClock_AfterAGapUsesTheLaterSegment()
    {
        var timeline = new AudioTimeline();
        timeline.Add(Start, 2000);
        // The device was offline for a minute.
        timeline.Add(Start.AddMinutes(1), 2000);

        timeline.ToWallClock(2500).Should().Be(Start.AddMinutes(1).AddMilliseconds(500));
    }
}
