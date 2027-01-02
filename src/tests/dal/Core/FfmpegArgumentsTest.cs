using AwesomeAssertions;
using TNO.Core.Processes;

namespace TNO.Test.DAL.Core;

/// <summary>
/// FfmpegArguments: each operation builds its argument list from absolute paths, and the concat manifest quotes every clip.
/// </summary>
public sealed class FfmpegArgumentsTest
{
    private static readonly string MediaDirectory = Path.Combine(Path.GetTempPath(), "media files");
    private static readonly string Input = Path.Combine(MediaDirectory, "evening news.mp4");
    private static readonly string Output = Path.Combine(MediaDirectory, "evening news_1.mp4");

    [Fact]
    public void Clip_ReturnsExpectedArguments()
    {
        var arguments = FfmpegArguments.Clip(Input, 30, 75, Output);

        arguments.Should().Equal(
            "-nostdin", "-ss", "30", "-t", "45", "-protocol_whitelist", "file", "-i", Input, "-c:a", "copy", Output);
    }

    [Fact]
    public void Join_ReturnsExpectedArguments()
    {
        var manifest = Path.Combine(MediaDirectory, ".mux", "clip-1.txt");

        var arguments = FfmpegArguments.Join(manifest, Output);

        arguments.Should().Equal(
            "-nostdin", "-f", "concat", "-safe", "0", "-protocol_whitelist", "file", "-i", manifest, Output);
    }

    [Fact]
    public void ProbeDuration_ReturnsExpectedArguments()
    {
        var arguments = FfmpegArguments.ProbeDuration(Input);

        arguments.Should().Equal(
            "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1",
            "-protocol_whitelist", "file", Input);
        arguments.Should().NotContain("-nostdin");
    }

    [Fact]
    public void Convert_ReturnsExpectedArguments()
    {
        var output = Path.Combine(MediaDirectory, "evening news.mp3");

        var arguments = FfmpegArguments.Convert(Input, output);

        arguments.Should().Equal("-nostdin", "-protocol_whitelist", "file", "-i", Input, "-y", output);
    }

    [Fact]
    public void ExtractAudio_ReturnsExpectedArguments()
    {
        var output = Path.Combine(MediaDirectory, "evening news.wav");

        var arguments = FfmpegArguments.ExtractAudio(Input, output);

        arguments.Should().Equal("-nostdin", "-protocol_whitelist", "file", "-i", Input, "-y", output);
    }

    [Fact]
    public void AutoClip_ReturnsExpectedArguments()
    {
        var arguments = FfmpegArguments.AutoClip(Input, 12.34567, 60, Output);

        arguments.Should().Equal(
            "-nostdin", "-y", "-ss", "12.346", "-protocol_whitelist", "file", "-i", Input, "-t", "60", "-c", "copy", Output);
    }

    [Fact]
    public void Normalize_ReturnsExpectedArguments()
    {
        var output = Path.Combine(MediaDirectory, "evening news.16000hz.normalized.wav");

        var arguments = FfmpegArguments.Normalize(Input, 16000, output);

        arguments.Should().Equal(
            "-nostdin", "-y", "-protocol_whitelist", "file", "-i", Input, "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le", output);
    }

    [Theory]
    [InlineData("evening news.mp4")]
    [InlineData("media/evening news.mp4")]
    [InlineData("-evening.mp4")]
    [InlineData("")]
    public void Builders_RelativePath_IsRefused(string path)
    {
        var builders = new Action[]
        {
            () => FfmpegArguments.Clip(path, 0, 1, Output),
            () => FfmpegArguments.Clip(Input, 0, 1, path),
            () => FfmpegArguments.Join(path, Output),
            () => FfmpegArguments.Join(Input, path),
            () => FfmpegArguments.ProbeDuration(path),
            () => FfmpegArguments.Convert(path, Output),
            () => FfmpegArguments.Convert(Input, path),
            () => FfmpegArguments.ExtractAudio(path, Output),
            () => FfmpegArguments.ExtractAudio(Input, path),
            () => FfmpegArguments.AutoClip(path, 0, 1, Output),
            () => FfmpegArguments.AutoClip(Input, 0, 1, path),
            () => FfmpegArguments.Normalize(path, 16000, Output),
            () => FfmpegArguments.Normalize(Input, 16000, path),
            () => FfmpegArguments.ConcatManifest([path]),
        };

        foreach (var build in builders)
            build.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void AutoClip_NonFinitePosition_IsRefused(double value)
    {
        var start = () => FfmpegArguments.AutoClip(Input, value, 1, Output);
        var duration = () => FfmpegArguments.AutoClip(Input, 0, value, Output);

        start.Should().Throw<ArgumentOutOfRangeException>();
        duration.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-8000)]
    public void Normalize_SampleRateNotPositive_IsRefused(int sampleRate)
    {
        var build = () => FfmpegArguments.Normalize(Input, sampleRate, Output);

        build.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ConcatManifest_NamesWithSpacesAndApostrophes_AreQuoted()
    {
        var first = Path.Combine(MediaDirectory, "clip_1.mp4");
        var second = Path.Combine(MediaDirectory, "o'brien interview_2.mp4");
        var third = Path.Combine(MediaDirectory, "it's a 'quote'_3.mp4");

        var manifest = FfmpegArguments.ConcatManifest([first, second, third]);

        manifest.Should().Be(
            $"file '{first}'\n" +
            $"file '{Path.Combine(MediaDirectory, @"o'\''brien interview_2.mp4")}'\n" +
            $"file '{Path.Combine(MediaDirectory, @"it'\''s a '\''quote'\''_3.mp4")}'\n");
    }

    [Theory]
    [InlineData("clip\n_1.mp4")]
    [InlineData("clip\r_1.mp4")]
    [InlineData("clip\t_1.mp4")]
    [InlineData("clip\0_1.mp4")]
    public void ConcatManifest_NameWithControlCharacter_IsRefused(string name)
    {
        var build = () => FfmpegArguments.ConcatManifest([Path.Combine(MediaDirectory, "clip_0.mp4"), Path.Combine(MediaDirectory, name)]);

        build.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ConcatManifest_NoClips_IsRefused()
    {
        var build = () => FfmpegArguments.ConcatManifest([]);

        build.Should().Throw<ArgumentException>();
    }
}
