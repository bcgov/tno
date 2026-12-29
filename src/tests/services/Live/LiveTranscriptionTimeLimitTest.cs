using AwesomeAssertions;
using TNO.Services.LiveTranscription.Config;

namespace TNO.Test.Services.Live;

/// <summary>
/// LiveTranscriptionOptions: the time limits for decoding a segment and building a recording.
/// </summary>
public class LiveTranscriptionTimeLimitTest
{
    [Fact]
    public void Defaults_Are120SecondsAnd60Minutes()
    {
        var options = new LiveTranscriptionOptions();

        options.GetSegmentDecodeTimeout().Should().Be(TimeSpan.FromSeconds(120));
        options.GetRecordingTimeout().Should().Be(TimeSpan.FromMinutes(60));
    }

    [Fact]
    public void ConfiguredValues_AreUsed()
    {
        var options = new LiveTranscriptionOptions { SegmentDecodeTimeoutSeconds = 30, RecordingTimeoutMinutes = 5 };

        options.GetSegmentDecodeTimeout().Should().Be(TimeSpan.FromSeconds(30));
        options.GetRecordingTimeout().Should().Be(TimeSpan.FromMinutes(5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ValuesBelowOne_UseTheDefaults(int value)
    {
        var options = new LiveTranscriptionOptions { SegmentDecodeTimeoutSeconds = value, RecordingTimeoutMinutes = value };

        options.GetSegmentDecodeTimeout().Should().Be(TimeSpan.FromSeconds(120));
        options.GetRecordingTimeout().Should().Be(TimeSpan.FromMinutes(60));
    }
}
