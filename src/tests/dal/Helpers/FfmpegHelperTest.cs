using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using TNO.Core.Processes;
using TNO.DAL.Config;
using TNO.DAL.Helpers;

namespace TNO.Test.DAL.Helpers;

/// <summary>
/// FfmpegHelper: each operation starts the configured program once, directly, with its argument list,
/// and a join's concat manifest exists only while FFmpeg runs.
/// The stand-in program is a shell script that records its arguments, so these tests need a POSIX shell.
/// The tests that run the real FFmpeg and ffprobe are skipped when they are not on the path.
/// </summary>
public sealed class FfmpegHelperTest : IDisposable
{
    #region Variables
    private const string Shell = "/bin/sh";
    private const string Prefix = "it's a clip";
    private readonly string _folder;
    private readonly string _source;
    #endregion

    #region Constructors
    public FfmpegHelperTest()
    {
        _folder = Directory.CreateTempSubdirectory("tno-ffmpeg-helper-test-").FullName;
        _source = Path.Combine(_folder, "source.wav");
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }
    #endregion

    #region Tests
    [Fact]
    public async Task CreateClip_StartsFfmpegOnceWithClipArguments()
    {
        var program = StandIn();
        File.WriteAllText(_source, "");
        File.WriteAllText(Path.Combine(_folder, "clip_1.wav"), "");

        var output = await FfmpegHelper.CreateClipAsync(_source, 2, 5, "clip", Options(program));

        output.Should().Be(Path.Combine(_folder, "clip_2.wav"));
        program.Runs().Should().ContainSingle().Which.Should().Equal(
            "-nostdin", "-ss", "2", "-t", "3", "-protocol_whitelist", "file", "-i", _source, "-c:a", "copy", output);
    }

    [Fact]
    public async Task CreateClip_Failure_Throws()
    {
        var program = StandIn(exitCode: 1, error: "cannot read input");
        File.WriteAllText(_source, "");

        var act = () => FfmpegHelper.CreateClipAsync(_source, 0, 1, "clip", Options(program));

        var thrown = await act.Should().ThrowExactlyAsync<Exception>().WithMessage($"An unexpected error occurred while creating clip '{_source}'");
        thrown.Which.InnerException!.Message.Should().Contain("cannot read input");
        program.Runs().Should().ContainSingle();
    }

    [Fact]
    public async Task Failure_KeepsOnlyTheEndOfTheErrorOutput()
    {
        var error = string.Concat(Enumerable.Range(0, 500).Select(line => $"line {line:000}\n")) + "final failure";
        error.Length.Should().BeGreaterThan(FfmpegHelper.MaxErrorOutputChars);
        var program = StandIn(exitCode: 1, error: error);
        File.WriteAllText(_source, "");

        var act = () => FfmpegHelper.CreateClipAsync(_source, 0, 1, "clip", Options(program));

        var inner = (await act.Should().ThrowExactlyAsync<Exception>()).Which.InnerException!.Message;
        inner.Length.Should().Be(FfmpegHelper.MaxErrorOutputChars);
        inner.Should().Be(error[^FfmpegHelper.MaxErrorOutputChars..]);
    }

    [Fact]
    public async Task JoinClips_StartsFfmpegOnceWithJoinArguments()
    {
        var program = StandIn();
        File.WriteAllText(_source, "");
        var second = CreateFile($"{Prefix}_2.wav");
        var first = CreateFile($"{Prefix}_1.wav");
        CreateFile("other_1.wav");
        CreateFile($"{Prefix}_1.mp3");

        var output = await FfmpegHelper.JoinClipsAsync(_source, Prefix, Options(program));

        output.Should().Be(Path.Combine(_folder, $"{Prefix}-final.wav"));
        var arguments = program.Runs().Should().ContainSingle().Which;
        var manifest = arguments[8];
        arguments.Should().Equal(
            "-nostdin", "-f", "concat", "-safe", "0", "-protocol_whitelist", "file", "-i", manifest, output);
        Path.GetDirectoryName(manifest).Should().Be(Path.Combine(_folder, ".mux"));
        Path.GetFileName(manifest).Should().MatchRegex($"^{Regex.Escape(Prefix)}-[0-9a-f]{{8}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{12}}\\.txt$");
        program.Manifests().Should().ContainSingle().Which.Should().Be(FfmpegArguments.ConcatManifest([first, second]));
        ManifestsLeft().Should().BeEmpty();
    }

    [Fact]
    public async Task JoinClips_EachJoinHasItsOwnManifest()
    {
        var program = StandIn();
        File.WriteAllText(_source, "");
        CreateFile($"{Prefix}_1.wav");

        await FfmpegHelper.JoinClipsAsync(_source, Prefix, Options(program));
        await FfmpegHelper.JoinClipsAsync(_source, Prefix, Options(program));

        var manifests = program.Runs().Select(arguments => arguments[8]).ToArray();
        manifests.Should().HaveCount(2).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task JoinClips_Failure_LeavesNoManifest()
    {
        var program = StandIn(exitCode: 1, error: "cannot join");
        File.WriteAllText(_source, "");
        CreateFile($"{Prefix}_1.wav");

        var act = () => FfmpegHelper.JoinClipsAsync(_source, Prefix, Options(program));

        var thrown = await act.Should().ThrowExactlyAsync<Exception>().WithMessage($"An unexpected error occurred while joining clip '{_source}'");
        thrown.Which.InnerException!.Message.Should().Contain("cannot join");
        program.Runs().Should().ContainSingle();
        program.Manifests().Should().ContainSingle();
        ManifestsLeft().Should().BeEmpty();
    }

    [Fact]
    public async Task JoinClips_NoMatchingClip_StartsNoProcess()
    {
        var program = StandIn();
        File.WriteAllText(_source, "");
        CreateFile("other_1.wav");

        var act = () => FfmpegHelper.JoinClipsAsync(_source, Prefix, Options(program));

        await act.Should().ThrowExactlyAsync<Exception>().WithMessage($"An unexpected error occurred while joining clip '{_source}'");
        program.Runs().Should().BeEmpty();
        Directory.Exists(Path.Combine(_folder, ".mux")).Should().BeFalse();
    }

    [Fact]
    public async Task GetVideoDuration_StartsFfprobeOnceWithProbeArguments()
    {
        var program = StandIn(output: "12.345\n");
        File.WriteAllText(_source, "");

        var duration = await FfmpegHelper.GetVideoDurationAsync(_source, Options(probe: program));

        duration.Should().Be(12.345);
        program.Runs().Should().ContainSingle().Which.Should().Equal(
            "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", "-protocol_whitelist", "file", _source);
    }

    [Fact]
    public async Task GetVideoDuration_NoDuration_Throws()
    {
        var program = StandIn(output: "N/A\n");
        File.WriteAllText(_source, "");

        var act = () => FfmpegHelper.GetVideoDurationAsync(_source, Options(probe: program));

        await act.Should().ThrowExactlyAsync<Exception>().WithMessage($"An unexpected error occurred while probing video '{_source}'");
    }

    [Fact]
    public async Task GetVideoDuration_MissingFile_StartsNoProcess()
    {
        var program = StandIn(output: "1\n");

        var act = () => FfmpegHelper.GetVideoDurationAsync(_source, Options(probe: program));

        await act.Should().ThrowExactlyAsync<FileNotFoundException>();
        program.Runs().Should().BeEmpty();
    }

    [Fact]
    public async Task RealFfmpeg_CreateClip_HasRequestedDuration()
    {
        var (ffmpeg, ffprobe) = RequireFfmpeg();
        await CreateToneAsync(ffmpeg, _source, 6);
        var options = new StorageOptions { FFmpegPath = ffmpeg, FFprobePath = ffprobe };

        var clip = await FfmpegHelper.CreateClipAsync(_source, 1, 3, Prefix, options);

        clip.Should().Be(Path.Combine(_folder, $"{Prefix}_1.wav"));
        (await FfmpegHelper.GetVideoDurationAsync(clip, options)).Should().BeApproximately(2, 0.1);
    }

    [Fact]
    public async Task RealFfmpeg_JoinClipsWithSpaceAndApostrophe_DurationIsSum()
    {
        var (ffmpeg, ffprobe) = RequireFfmpeg();
        await CreateToneAsync(ffmpeg, _source, 6);
        var options = new StorageOptions { FFmpegPath = ffmpeg, FFprobePath = ffprobe };
        var first = await FfmpegHelper.CreateClipAsync(_source, 0, 2, Prefix, options);
        var second = await FfmpegHelper.CreateClipAsync(_source, 3, 6, Prefix, options);
        var expected = await FfmpegHelper.GetVideoDurationAsync(first, options) + await FfmpegHelper.GetVideoDurationAsync(second, options);

        var joined = await FfmpegHelper.JoinClipsAsync(_source, Prefix, options);

        joined.Should().Be(Path.Combine(_folder, $"{Prefix}-final.wav"));
        expected.Should().BeApproximately(5, 0.1);
        (await FfmpegHelper.GetVideoDurationAsync(joined, options)).Should().BeApproximately(expected, 0.05);
        ManifestsLeft().Should().BeEmpty();
    }
    #endregion

    #region Helpers
    private static StorageOptions Options(StandInProgram? ffmpeg = null, StandInProgram? probe = null) => new()
    {
        FFmpegPath = ffmpeg?.Path ?? "",
        FFprobePath = probe?.Path ?? "",
    };

    private string CreateFile(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "");
        return path;
    }

    /// <summary>
    /// The manifests still in the manifest folder.
    /// </summary>
    private string[] ManifestsLeft()
    {
        var folder = Path.Combine(_folder, ".mux");
        return Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder) : [];
    }

    /// <summary>
    /// Create an executable script that records each run's arguments and a copy of the file after '-i',
    /// writes 'output' to standard output and 'error' to standard error, and exits with 'exitCode'.
    /// </summary>
    private StandInProgram StandIn(int exitCode = 0, string output = "", string error = "")
    {
        Assert.SkipUnless(File.Exists(Shell), $"These tests run a stand-in program with {Shell}.");
        var folder = Directory.CreateDirectory(Path.Combine(_folder, $"stand-in-{Guid.NewGuid():N}")).FullName;
        var path = Path.Combine(folder, "program.sh");
        File.WriteAllText(Path.Combine(folder, "output.txt"), output);
        File.WriteAllText(Path.Combine(folder, "error.txt"), error);
        File.WriteAllText(path, $"""
            #!{Shell}
            here='{folder}'
            run=$(ls "$here" | grep -c '^run-')
            for argument in "$@"; do printf '%s\0' "$argument"; done > "$here/run-$run.args"
            previous=''
            for argument in "$@"; do
                if [ "$previous" = '-i' ] && [ -f "$argument" ]; then cat "$argument" > "$here/run-$run.input"; fi
                previous="$argument"
            done
            cat "$here/output.txt"
            cat "$here/error.txt" >&2
            exit {exitCode}
            """.ReplaceLineEndings("\n") + "\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new StandInProgram(folder, path);
    }

    /// <summary>
    /// The real FFmpeg and ffprobe, or a skip when either is not on the path.
    /// </summary>
    private static (string FFmpeg, string FFprobe) RequireFfmpeg()
    {
        var ffmpeg = FindOnPath("ffmpeg");
        var ffprobe = FindOnPath("ffprobe");
        Assert.SkipWhen(ffmpeg == null || ffprobe == null, "FFmpeg and ffprobe are not on the path.");
        return (ffmpeg!, ffprobe!);
    }

    private static string? FindOnPath(string name)
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var names = OperatingSystem.IsWindows() ? new[] { $"{name}.exe" } : new[] { name };
        return folders.SelectMany(folder => names.Select(file => Path.Combine(folder, file))).FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Write a mono 16-bit PCM tone of 'seconds' seconds to 'path'.
    /// </summary>
    private static async Task CreateToneAsync(string ffmpeg, string path, int seconds)
    {
        var result = await ProcessRunner.RunAsync(ffmpeg,
            ["-nostdin", "-v", "error", "-f", "lavfi", "-i", $"sine=frequency=440:sample_rate=16000:duration={seconds}", "-c:a", "pcm_s16le", "-ac", "1", path],
            new ProcessRunOptions { Timeout = TimeSpan.FromMinutes(2) },
            TestContext.Current.CancellationToken);
        result.ExitCode.Should().Be(0, result.StandardError);
    }

    /// <summary>
    /// A stand-in program and the record of its runs, in the order they started.
    /// </summary>
    private sealed record StandInProgram(string Folder, string Path)
    {
        public string[][] Runs() => RunFiles(".args")
            .Select(file => File.ReadAllText(file, Encoding.UTF8).Split('\0').SkipLast(1).ToArray())
            .ToArray();

        public string[] Manifests() => RunFiles(".input").Select(file => File.ReadAllText(file, Encoding.UTF8)).ToArray();

        private string[] RunFiles(string extension) => Directory.GetFiles(Folder, $"run-*{extension}")
            .OrderBy(file => int.Parse(System.IO.Path.GetFileNameWithoutExtension(file)["run-".Length..]))
            .ToArray();
    }
    #endregion
}
