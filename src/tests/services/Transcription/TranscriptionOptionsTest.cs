using TNO.Services.Transcription.Config;

namespace TNO.Test.Services.Transcription;

/// <summary>
/// TranscriptionOptions: the ffmpeg executable and the time limit for extracting the audio of one file.
/// </summary>
public class TranscriptionOptionsTest
{
    [Fact]
    public void Defaults_AreFfmpegAnd120Minutes()
    {
        var options = new TranscriptionOptions();

        Assert.Equal("ffmpeg", options.FFmpegPath);
        Assert.Equal(120, options.AudioExtractionTimeoutMinutes);
        Assert.Equal(TimeSpan.FromMinutes(120), options.GetAudioExtractionTimeout());
    }

    [Fact]
    public void ConfiguredTimeout_IsUsed()
    {
        var options = new TranscriptionOptions { AudioExtractionTimeoutMinutes = 45 };

        Assert.Equal(TimeSpan.FromMinutes(45), options.GetAudioExtractionTimeout());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void TimeoutBelowOne_UsesTheDefault(int minutes)
    {
        var options = new TranscriptionOptions { AudioExtractionTimeoutMinutes = minutes };

        Assert.Equal(TimeSpan.FromMinutes(120), options.GetAudioExtractionTimeout());
    }
}
