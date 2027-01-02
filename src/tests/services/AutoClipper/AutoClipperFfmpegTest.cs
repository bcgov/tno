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
        var arguments = ReceivedArguments();
        arguments[..^1].Should().Equal(
            "-nostdin",
            "-y",
            "-protocol_whitelist", "file",
            "-i", source,
            "-ar", "16000",
            "-ac", "1",
            "-c:a", "pcm_s16le");
        Path.GetDirectoryName(arguments[^1]).Should().Be(Path.GetDirectoryName(source));
        Path.GetFileName(arguments[^1]).Should().MatchRegex(@"^morning show's clip\.16000hz\.normalized\.[0-9a-f]{32}\.partial\.wav$");
    }

    [Fact]
    public async Task Normalize_Succeeds_FileIsAtTheNormalizedNameAndNoWorkingFileRemains()
    {
        var normalizer = Normalizer(StandIn(0));
        var source = SourceFile("news.mp3");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-5));

        var normalized = await normalizer.NormalizeAsync(source, 16000, TestContext.Current.CancellationToken);

        File.ReadAllText(normalized).Should().Be("audio");
        WorkingFiles(source).Should().BeEmpty();

        // The finished file is used again; ffmpeg is not started a second time.
        await normalizer.NormalizeAsync(source, 16000, TestContext.Current.CancellationToken);
        StartCount().Should().Be(1);
    }

    [Fact]
    public async Task Normalize_FfmpegFails_NoFileAtTheNormalizedNameAndTheNextCallRunsAgain()
    {
        var normalizer = Normalizer(StandIn(1));
        var source = SourceFile("news.mp3");
        var normalized = Path.Combine(Path.GetDirectoryName(source)!, "news.16000hz.normalized.wav");

        var act = () => normalizer.NormalizeAsync(source, 16000, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
        File.Exists(normalized).Should().BeFalse();
        WorkingFiles(source).Should().BeEmpty();

        await act.Should().ThrowAsync<InvalidOperationException>();
        StartCount().Should().Be(2);
    }

    [Fact]
    public async Task Normalize_TimeLimitPasses_NoFileAtTheNormalizedNameAndTheNextCallRunsAgain()
    {
        var options = new ShortTimeLimitOptions { FFmpegPath = StandIn(0, sleep: true) };
        var normalizer = new AudioNormalizer(Options.Create<AutoClipperOptions>(options), NullLogger<AudioNormalizer>.Instance);
        var source = SourceFile("news.mp3");
        var normalized = Path.Combine(Path.GetDirectoryName(source)!, "news.16000hz.normalized.wav");

        var act = () => normalizer.NormalizeAsync(source, 16000, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<TimeoutException>();
        File.Exists(normalized).Should().BeFalse();
        WorkingFiles(source).Should().BeEmpty();

        await act.Should().ThrowAsync<TimeoutException>();
        StartCount().Should().Be(2);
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

    #region Classes
    /// <summary>
    /// Options with a normalize time limit of one second, so a test does not wait for the configured minutes.
    /// </summary>
    private sealed class ShortTimeLimitOptions : AutoClipperOptions
    {
        public override TimeSpan GetNormalizeTimeout() => TimeSpan.FromSeconds(1);
    }
    #endregion

    #region Helpers
    /// <summary>
    /// Write the stand-in for ffmpeg: it records one line per start and its arguments, writes "audio" to its last argument
    /// (the output), writes a line to standard error and exits with 'exitCode'. With 'sleep' it waits instead of exiting.
    /// </summary>
    /// <param name="exitCode"></param>
    /// <param name="sleep"></param>
    /// <returns>The path of the executable script.</returns>
    private string StandIn(int exitCode, bool sleep = false)
    {
        var path = Path.Combine(_folder, "ffmpeg-stand-in.sh");
        File.WriteAllText(path, $"""
            #!/bin/sh
            printf 'started\n' >> '{_folder}/starts.log'
            for argument in "$@"; do printf '%s\0' "$argument"; done > '{_folder}/arguments.bin'
            for argument in "$@"; do output="$argument"; done
            printf 'audio' > "$output"
            printf 'stand-in error\n' >&2
            {(sleep ? "exec sleep 900" : "")}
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

    /// <summary>
    /// The working files of conversions of 'source' left in its folder.
    /// </summary>
    /// <param name="source"></param>
    /// <returns></returns>
    private static string[] WorkingFiles(string source)
    {
        return Directory.GetFiles(Path.GetDirectoryName(source)!, "*.partial.wav");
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
