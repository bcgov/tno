using System.Globalization;
using System.Text;

namespace TNO.Core.Processes;

/// <summary>
/// FfmpegArguments static class, builds the argument lists for the FFmpeg and ffprobe file operations.
/// Each list is passed to the program as given (see 'ProcessRunner'); nothing is a command string.
/// FFmpeg lists start with '-nostdin', and every input is preceded by '-protocol_whitelist file', so only local files are read.
/// Every path must be absolute.
/// </summary>
public static class FfmpegArguments
{
    #region Variables
    /// <summary>
    /// The only protocol FFmpeg and ffprobe may use to open an input.
    /// </summary>
    public const string ProtocolWhitelist = "file";
    #endregion

    #region Methods
    /// <summary>
    /// Copy the audio from 'start' to 'end' seconds of 'input' into 'output'.
    /// </summary>
    /// <param name="input">Absolute path to the source file.</param>
    /// <param name="start">Starting position in seconds.</param>
    /// <param name="end">Ending position in seconds.</param>
    /// <param name="output">Absolute path to the file to create.</param>
    /// <returns>The FFmpeg arguments.</returns>
    /// <exception cref="ArgumentException">A path is not absolute.</exception>
    public static IReadOnlyList<string> Clip(string input, int start, int end, string output)
    {
        RequireAbsolute(input, nameof(input));
        RequireAbsolute(output, nameof(output));
        return
        [
            "-nostdin",
            "-ss", start.ToString(CultureInfo.InvariantCulture),
            "-t", (end - start).ToString(CultureInfo.InvariantCulture),
            "-protocol_whitelist", ProtocolWhitelist,
            "-i", input,
            "-c:a", "copy",
            output,
        ];
    }

    /// <summary>
    /// Join the clips listed in the concat manifest 'manifest' (see 'ConcatManifest') into 'output'.
    /// </summary>
    /// <param name="manifest">Absolute path to the concat manifest.</param>
    /// <param name="output">Absolute path to the file to create.</param>
    /// <returns>The FFmpeg arguments.</returns>
    /// <exception cref="ArgumentException">A path is not absolute.</exception>
    public static IReadOnlyList<string> Join(string manifest, string output)
    {
        RequireAbsolute(manifest, nameof(manifest));
        RequireAbsolute(output, nameof(output));
        return
        [
            "-nostdin",
            "-f", "concat",
            "-safe", "0",
            "-protocol_whitelist", ProtocolWhitelist,
            "-i", manifest,
            output,
        ];
    }

    /// <summary>
    /// Write the duration of 'input' in seconds, and nothing else, to standard output.
    /// These are ffprobe arguments: ffprobe has no '-nostdin' option.
    /// </summary>
    /// <param name="input">Absolute path to the media file.</param>
    /// <returns>The ffprobe arguments.</returns>
    /// <exception cref="ArgumentException">The path is not absolute.</exception>
    public static IReadOnlyList<string> ProbeDuration(string input)
    {
        RequireAbsolute(input, nameof(input));
        return
        [
            "-v", "error",
            "-show_entries", "format=duration",
            "-of", "default=noprint_wrappers=1:nokey=1",
            "-protocol_whitelist", ProtocolWhitelist,
            input,
        ];
    }

    /// <summary>
    /// Convert 'input' to the format of the extension of 'output', replacing 'output' when it exists.
    /// </summary>
    /// <param name="input">Absolute path to the source file.</param>
    /// <param name="output">Absolute path to the file to create.</param>
    /// <returns>The FFmpeg arguments.</returns>
    /// <exception cref="ArgumentException">A path is not absolute.</exception>
    public static IReadOnlyList<string> Convert(string input, string output)
    {
        RequireAbsolute(input, nameof(input));
        RequireAbsolute(output, nameof(output));
        return
        [
            "-nostdin",
            "-protocol_whitelist", ProtocolWhitelist,
            "-i", input,
            "-y",
            output,
        ];
    }

    /// <summary>
    /// Extract the audio of 'input' into 'output' for transcription, replacing 'output' when it exists.
    /// </summary>
    /// <param name="input">Absolute path to the source file.</param>
    /// <param name="output">Absolute path to the audio file to create.</param>
    /// <returns>The FFmpeg arguments.</returns>
    /// <exception cref="ArgumentException">A path is not absolute.</exception>
    public static IReadOnlyList<string> ExtractAudio(string input, string output)
    {
        RequireAbsolute(input, nameof(input));
        RequireAbsolute(output, nameof(output));
        return
        [
            "-nostdin",
            "-protocol_whitelist", ProtocolWhitelist,
            "-i", input,
            "-y",
            output,
        ];
    }

    /// <summary>
    /// Copy 'duration' seconds of 'input' from 'start' seconds into 'output', replacing 'output' when it exists.
    /// Seconds are written with up to three decimal places.
    /// </summary>
    /// <param name="input">Absolute path to the source file.</param>
    /// <param name="start">Starting position in seconds.</param>
    /// <param name="duration">Length of the clip in seconds.</param>
    /// <param name="output">Absolute path to the clip to create.</param>
    /// <returns>The FFmpeg arguments.</returns>
    /// <exception cref="ArgumentException">A path is not absolute.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A position is not a finite number.</exception>
    public static IReadOnlyList<string> AutoClip(string input, double start, double duration, string output)
    {
        RequireAbsolute(input, nameof(input));
        RequireAbsolute(output, nameof(output));
        RequireFinite(start, nameof(start));
        RequireFinite(duration, nameof(duration));
        return
        [
            "-nostdin",
            "-y",
            "-ss", start.ToString("0.###", CultureInfo.InvariantCulture),
            "-protocol_whitelist", ProtocolWhitelist,
            "-i", input,
            "-t", duration.ToString("0.###", CultureInfo.InvariantCulture),
            "-c", "copy",
            output,
        ];
    }

    /// <summary>
    /// Convert 'input' to a mono 16-bit PCM wav file at 'sampleRate' Hz, replacing 'output' when it exists.
    /// </summary>
    /// <param name="input">Absolute path to the source file.</param>
    /// <param name="sampleRate">The sample rate of the output in Hz.</param>
    /// <param name="output">Absolute path to the wav file to create.</param>
    /// <returns>The FFmpeg arguments.</returns>
    /// <exception cref="ArgumentException">A path is not absolute.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The sample rate is not positive.</exception>
    public static IReadOnlyList<string> Normalize(string input, int sampleRate, string output)
    {
        RequireAbsolute(input, nameof(input));
        RequireAbsolute(output, nameof(output));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        return
        [
            "-nostdin",
            "-y",
            "-protocol_whitelist", ProtocolWhitelist,
            "-i", input,
            "-ar", sampleRate.ToString(CultureInfo.InvariantCulture),
            "-ac", "1",
            "-c:a", "pcm_s16le",
            output,
        ];
    }

    /// <summary>
    /// Build the text of a concat manifest for 'Join': one line "file '&lt;path&gt;'" per clip, in the order given, each ending with '\n'.
    /// Inside the quotes each "'" is written as "'\''", as the concat grammar requires.
    /// </summary>
    /// <param name="clips">Absolute paths to the clips to join.</param>
    /// <returns>The manifest text.</returns>
    /// <exception cref="ArgumentException">There are no clips, or a path is not absolute or contains a control character.</exception>
    public static string ConcatManifest(IEnumerable<string> clips)
    {
        ArgumentNullException.ThrowIfNull(clips);
        var manifest = new StringBuilder();
        foreach (var clip in clips)
        {
            RequireAbsolute(clip, nameof(clips));
            if (clip.Any(Char.IsControl))
                throw new ArgumentException("A clip path cannot contain control characters.", nameof(clips));
            manifest.Append("file '").Append(clip.Replace("'", @"'\''")).Append("'\n");
        }
        if (manifest.Length == 0)
            throw new ArgumentException("At least one clip is required.", nameof(clips));
        return manifest.ToString();
    }

    /// <summary>
    /// Require 'path' to be an absolute path.
    /// </summary>
    /// <param name="path"></param>
    /// <param name="name"></param>
    /// <exception cref="ArgumentException">The path is empty or not absolute.</exception>
    private static void RequireAbsolute(string path, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, name);
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("The path must be absolute.", name);
    }

    /// <summary>
    /// Require 'value' to be a finite number.
    /// </summary>
    /// <param name="value"></param>
    /// <param name="name"></param>
    /// <exception cref="ArgumentOutOfRangeException">The value is not finite.</exception>
    private static void RequireFinite(double value, string name)
    {
        if (!Double.IsFinite(value))
            throw new ArgumentOutOfRangeException(name, value, "The value must be a finite number.");
    }
    #endregion
}
