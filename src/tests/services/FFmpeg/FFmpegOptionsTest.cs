using TNO.Services.FFmpeg.Config;

namespace TNO.Test.Services.FFmpeg;

/// <summary>
/// FFmpegOptions: the ffmpeg executable and the conversion time limit have defaults, and a time limit below one minute uses the default.
/// </summary>
public class FFmpegOptionsTest
{
    [Fact]
    public void Defaults_RunFfmpegWithTwoHourLimit()
    {
        var options = new FFmpegOptions();

        Assert.Equal("ffmpeg", options.FFmpegPath);
        Assert.Equal(120, options.ConversionTimeoutMinutes);
        Assert.Equal(TimeSpan.FromMinutes(120), options.GetConversionTimeout());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ConversionTimeout_BelowOne_UsesDefault(int minutes)
    {
        var options = new FFmpegOptions { ConversionTimeoutMinutes = minutes };

        Assert.Equal(TimeSpan.FromMinutes(FFmpegOptions.DefaultConversionTimeoutMinutes), options.GetConversionTimeout());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(600)]
    public void ConversionTimeout_Positive_IsUsed(int minutes)
    {
        var options = new FFmpegOptions { ConversionTimeoutMinutes = minutes };

        Assert.Equal(TimeSpan.FromMinutes(minutes), options.GetConversionTimeout());
    }
}
