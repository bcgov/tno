using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TNO.Services.AutoClipper;
using TNO.Services.AutoClipper.Audio;
using TNO.Services.AutoClipper.Config;

namespace TNO.Test.Services.AutoClipper;

/// <summary>
/// The auto-clipper runs ffmpeg directly with an argument list to create clips and to convert audio for transcription.
/// The ffmpeg executable is a stand-in shell script that records how often it was started and the arguments it received,
/// so the tests need a POSIX shell and no FFmpeg.
/// </summary>
public sealed class AutoClipperFfmpegTest : IDisposable
{
    #region Variables
    private const string Shell = "/bin/sh";
    private readonly string _folder;
    #endregion

    #region Constructors
    public AutoClipperFfmpegTest()
    {
        Assert.SkipUnless(File.Exists(Shell), $"The stand-in for ffmpeg is a {Shell} script.");
        _folder = Directory.CreateTempSubdirectory("tno-auto-clipper-test-").FullName;
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }
    #endregion

    #region Tests
    [Fact]
    public async Task Clip_StartsFfmpegOnceWithTheClipArguments()
    {
        var options = new AutoClipperOptions { FFmpegPath = StandIn(0) };
        var source = SourceFile("morning show's clip.mp4");

        var clip = await AutoClipperManager.CreateClipFileAsync(options, source, "autoclip_7", TimeSpan.FromSeconds(12.5), TimeSpan.FromSeconds(42.25), TestContext.Current.CancellationToken);

        Path.GetDirectoryName(clip).Should().Be(Path.GetDirectoryName(source));
        Path.GetFileName(clip).Should().MatchRegex(@"^autoclip_7_[0-9a-f]{32}\.mp4$");
        StartCount().Should().Be(1);
        ReceivedArguments().Should().Equal(
            "-nostdin",
            "-y",
            "-ss", "12.5",
            "-protocol_whitelist", "file",
            "-i", source,
            "-t", "29.75",
            "-c", "copy",
            clip);
    }

    [Fact]
    public async Task Clip_ShorterThanOneSecond_LastsOneSecond()
    {
        var options = new AutoClipperOptions { FFmpegPath = StandIn(0) };
        var source = SourceFile("news.mp3");

        await AutoClipperManager.CreateClipFileAsync(options, source, "autoclip_7", TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3.2), TestContext.Current.CancellationToken);

        var arguments = ReceivedArguments();
        arguments[arguments.IndexOf("-t") + 1].Should().Be("1");
    }

    [Fact]
    public async Task Clip_FfmpegFails_Throws()
    {
        var options = new AutoClipperOptions { FFmpegPath = StandIn(1) };
        var source = SourceFile("news.mp3");

        var act = () => AutoClipperManager.CreateClipFileAsync(options, source, "autoclip_7", TimeSpan.Zero, TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*stand-in error*");
        StartCount().Should().Be(1);
    }

    [Fact]
    public async Task Normalize_StartsFfmpegOnceWithTheNormalizeArguments()
    {
        var normalizer = Normalizer(StandIn(0));
        var source = SourceFile("morning show's clip.mp4");

        var normalized = await normalizer.NormalizeAsync(source, 16000, TestContext.Current.CancellationToken);

        normalized.Should().Be(Path.Combine(Path.GetDirectoryName(source)!, "morning show's clip.16000hz.normalized.wav"));
        StartCount().Should().Be(1);
        ReceivedArguments().Should().Equal(
            "-nostdin",
            "-y",
            "-protocol_whitelist", "file",
            "-i", source,
            "-ar", "16000",
            "-ac", "1",
            "-c:a", "pcm_s16le",
            normalized);
    }

    [Fact]
    public async Task Normalize_FfmpegFails_Throws()
    {
        var normalizer = Normalizer(StandIn(1));
        var source = SourceFile("news.mp3");

        var act = () => normalizer.NormalizeAsync(source, 16000, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
        StartCount().Should().Be(1);
    }

    [Fact]
    public void TimeLimits_DefaultTo15And30Minutes()
    {
        var options = new AutoClipperOptions();

        options.FFmpegPath.Should().Be("ffmpeg");
        options.GetClipTimeout().Should().Be(TimeSpan.FromMinutes(15));
        options.GetNormalizeTimeout().Should().Be(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public void TimeLimits_ConfiguredValuesAreUsed()
    {
        var options = new AutoClipperOptions { ClipTimeoutMinutes = 2, NormalizeTimeoutMinutes = 5 };

        options.GetClipTimeout().Should().Be(TimeSpan.FromMinutes(2));
        options.GetNormalizeTimeout().Should().Be(TimeSpan.FromMinutes(5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void TimeLimits_ValuesBelowOne_UseTheDefaults(int value)
    {
        var options = new AutoClipperOptions { ClipTimeoutMinutes = value, NormalizeTimeoutMinutes = value };

        options.GetClipTimeout().Should().Be(TimeSpan.FromMinutes(15));
        options.GetNormalizeTimeout().Should().Be(TimeSpan.FromMinutes(30));
    }
    #endregion

    #region Helpers
    /// <summary>
    /// Write the stand-in for ffmpeg: it records one line per start and its arguments, writes a line to standard error and exits with 'exitCode'.
    /// </summary>
    /// <param name="exitCode"></param>
    /// <returns>The path of the executable script.</returns>
    private string StandIn(int exitCode)
    {
        var path = Path.Combine(_folder, "ffmpeg-stand-in.sh");
        File.WriteAllText(path, $"""
            #!/bin/sh
            printf 'started\n' >> '{_folder}/starts.log'
            for argument in "$@"; do printf '%s\0' "$argument"; done > '{_folder}/arguments.bin'
            printf 'stand-in error\n' >&2
            exit {exitCode}
            """.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    /// <summary>
    /// Create an empty source file in its own folder.
    /// </summary>
    /// <param name="name"></param>
    /// <returns>The absolute path of the file.</returns>
    private string SourceFile(string name)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "media")).FullName, name);
        File.WriteAllBytes(path, []);
        return path;
    }

    private static AudioNormalizer Normalizer(string ffmpegPath)
    {
        return new AudioNormalizer(Options.Create(new AutoClipperOptions { FFmpegPath = ffmpegPath }), NullLogger<AudioNormalizer>.Instance);
    }

    private int StartCount()
    {
        var log = Path.Combine(_folder, "starts.log");
        return File.Exists(log) ? File.ReadAllLines(log).Length : 0;
    }

    private List<string> ReceivedArguments()
    {
        var received = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_folder, "arguments.bin")));
        return [.. received.Split('\0', StringSplitOptions.None)[..^1]];
    }
    #endregion
}
