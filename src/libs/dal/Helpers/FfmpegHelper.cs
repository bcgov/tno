using System.Globalization;
using System.Text;
using TNO.Core.Processes;
using TNO.DAL.Config;

namespace TNO.DAL.Helpers;

/// <summary>
/// FfmpegHelper static class, provides helper methods to create and join clips with FFmpeg and to read durations with ffprobe.
/// The programs are started directly with their argument lists (see 'FfmpegArguments'); no shell is involved.
/// </summary>
public static class FfmpegHelper
{
    #region Variables
    /// <summary>
    /// The FFmpeg program used when the options name none.
    /// </summary>
    public const string DefaultFFmpegPath = "ffmpeg";

    /// <summary>
    /// The ffprobe program used when the options name none.
    /// </summary>
    public const string DefaultFFprobePath = "ffprobe";

    /// <summary>
    /// How long reading a duration may take when the options set no valid value, in seconds.
    /// </summary>
    public const int DefaultProbeTimeoutSeconds = 60;

    /// <summary>
    /// How long creating or joining clips may take when the options set no valid value, in minutes.
    /// </summary>
    public const int DefaultClipTimeoutMinutes = 15;

    /// <summary>
    /// How many characters of a failed program's standard error are kept in the inner exception: the end, where FFmpeg writes the failure.
    /// </summary>
    public const int MaxErrorOutputChars = 2_000;

    /// <summary>
    /// The folder, beside the clips, that holds the concat manifests while clips are joined.
    /// </summary>
    private const string ManifestFolder = ".mux";
    #endregion

    #region methods
    /// <summary>
    /// Run FFmpeg and create a clip from the file at the specified 'path'.
    /// </summary>
    /// <param name="path">Full path to the source file.</param>
    /// <param name="start">Starting position in file.</param>
    /// <param name="end">Ending position in file.</param>
    /// <param name="outputName">The name of the file to create.</param>
    /// <param name="options">Which program to run and how long it may take. Null uses the defaults.</param>
    /// <returns>Full path to the clip created.</returns>
    /// <exception cref="TimeoutException">FFmpeg did not finish in time and was stopped.</exception>
    public static async Task<string> CreateClipAsync(string path, int start, int end, string outputName, StorageOptions? options = null)
    {
        var directory = Path.GetDirectoryName(path) ?? "";
        var ext = Path.GetExtension(path).Replace(".", "");

        // Ensures we keep creating new files and never overwrite.
        var count = Directory.GetFiles(directory, $"{outputName}_*.{ext}").Length;
        var output = $"{Path.Combine(directory, outputName)}_{count + 1}.{ext}";

        var result = await RunAsync(FFmpegPath(options), FfmpegArguments.Clip(path, start, end, output), ClipTimeout(options));
        // TODO: propagate exception properly.
        if (result.ExitCode != 0) throw new Exception($"An unexpected error occurred while creating clip '{path}'", ErrorOutput(result));
        return output;
    }

    /// <summary>
    /// Run FFmpeg and create a new clip by joining all clips matching the prefix and source file extension type.
    /// The clips are joined in ordinal order of their names.
    /// </summary>
    /// <param name="path">Full path to the source file.</param>
    /// <param name="prefix">Filename prefix to search for files to join.</param>
    /// <param name="options">Which program to run and how long it may take. Null uses the defaults.</param>
    /// <returns>Full path to the joined clip.</returns>
    /// <exception cref="TimeoutException">FFmpeg did not finish in time and was stopped.</exception>
    public static async Task<string> JoinClipsAsync(string path, string prefix, StorageOptions? options = null)
    {
        var ext = Path.GetExtension(path).Replace(".", "");
        var directory = Path.GetDirectoryName(path) ?? "";
        var output = Path.Combine(directory, $"{prefix}-final.{ext}");

        var clips = Directory.GetFileSystemEntries(directory, prefix + "_*." + ext);
        // TODO: propagate exception properly.
        if (clips.Length == 0) throw new Exception($"An unexpected error occurred while joining clip '{path}'");
        Array.Sort(clips, string.CompareOrdinal);

        // Each join has its own manifest, so two joins with the same prefix do not share one.
        var manifestFolder = Path.Combine(directory, ManifestFolder);
        var manifest = Path.Combine(manifestFolder, $"{prefix}-{Guid.NewGuid()}.txt");
        try
        {
            await WriteManifestAsync(manifest, FfmpegArguments.ConcatManifest(clips));

            var result = await RunAsync(FFmpegPath(options), FfmpegArguments.Join(manifest, output), ClipTimeout(options));
            // TODO: propagate exception properly.
            if (result.ExitCode != 0) throw new Exception($"An unexpected error occurred while joining clip '{path}'", ErrorOutput(result));
            return output;
        }
        finally
        {
            DeleteManifest(manifest);
        }
    }

    /// <summary>
    /// Get video duration in seconds
    /// </summary>
    /// <param name="path">Full path to the video file</param>
    /// <param name="options">Which program to run and how long it may take. Null uses the defaults.</param>
    /// <returns>Duration in seconds with 2 decimal places</returns>
    /// <exception cref="TimeoutException">ffprobe did not finish in time and was stopped.</exception>
    public static async Task<double> GetVideoDurationAsync(string path, StorageOptions? options = null)
    {
        if (string.IsNullOrEmpty(path))
            throw new ArgumentNullException(nameof(path));

        if (!File.Exists(path))
            throw new FileNotFoundException($"File not found: {path}");

        var result = await RunAsync(FFprobePath(options), FfmpegArguments.ProbeDuration(path), ProbeTimeout(options));
        var output = Encoding.UTF8.GetString(result.StandardOutput).Trim();

        if (result.ExitCode != 0 || output == "N/A")
            throw new Exception($"An unexpected error occurred while probing video '{path}'", ErrorOutput(result));

        return double.Parse(output, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Run the program with the arguments, giving it no input.
    /// </summary>
    /// <param name="fileName"></param>
    /// <param name="arguments"></param>
    /// <param name="timeout"></param>
    /// <returns></returns>
    private static Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> arguments, TimeSpan timeout)
    {
        return ProcessRunner.RunAsync(fileName, arguments, new ProcessRunOptions { Timeout = timeout });
    }

    /// <summary>
    /// The last 'MaxErrorOutputChars' characters of the program's standard error, as the inner exception of a failure, so that it is logged with it.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    private static Exception? ErrorOutput(ProcessResult result)
    {
        var error = result.StandardError.Trim();
        if (error.Length > MaxErrorOutputChars) error = error[^MaxErrorOutputChars..];
        return error.Length == 0 ? null : new InvalidOperationException(error);
    }

    /// <summary>
    /// Write the manifest, creating its folder.
    /// </summary>
    /// <param name="manifest"></param>
    /// <param name="text"></param>
    /// <returns></returns>
    private static async Task WriteManifestAsync(string manifest, string text)
    {
        var folder = Path.GetDirectoryName(manifest)!;
        var encoding = new UTF8Encoding(false);
        Directory.CreateDirectory(folder);
        try
        {
            await File.WriteAllTextAsync(manifest, text, encoding);
        }
        catch (DirectoryNotFoundException)
        {
            // Another join removed the empty folder in the meantime.
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(manifest, text, encoding);
        }
    }

    /// <summary>
    /// Delete the manifest, and its folder when no other manifest is in it.
    /// </summary>
    /// <param name="manifest"></param>
    private static void DeleteManifest(string manifest)
    {
        var folder = Path.GetDirectoryName(manifest)!;
        if (File.Exists(manifest)) File.Delete(manifest);
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (IOException)
        {
            // Another join wrote its manifest in the meantime; the folder stays for it.
        }
    }

    private static string FFmpegPath(StorageOptions? options) =>
        String.IsNullOrWhiteSpace(options?.FFmpegPath) ? DefaultFFmpegPath : options.FFmpegPath;

    private static string FFprobePath(StorageOptions? options) =>
        String.IsNullOrWhiteSpace(options?.FFprobePath) ? DefaultFFprobePath : options.FFprobePath;

    private static TimeSpan ClipTimeout(StorageOptions? options) =>
        TimeSpan.FromMinutes(options != null && options.ClipTimeoutMinutes >= 1 ? options.ClipTimeoutMinutes : DefaultClipTimeoutMinutes);

    private static TimeSpan ProbeTimeout(StorageOptions? options) =>
        TimeSpan.FromSeconds(options != null && options.ProbeTimeoutSeconds >= 1 ? options.ProbeTimeoutSeconds : DefaultProbeTimeoutSeconds);
    #endregion
}
