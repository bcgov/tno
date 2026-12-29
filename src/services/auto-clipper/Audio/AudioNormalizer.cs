using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.Core.Processes;
using TNO.Services.AutoClipper.Config;

namespace TNO.Services.AutoClipper.Audio;

/// <summary>
/// AudioNormalizer class, provides a way to normalize files to ensure we only send wav files for transcription.
/// </summary>
public class AudioNormalizer : IAudioNormalizer
{
    private readonly AutoClipperOptions _options;
    private readonly ILogger<AudioNormalizer> _logger;

    /// <summary>
    /// Creates a new instance of an AudioNormalizer object, initializes with specified parameters.
    /// </summary>
    /// <param name="options">The ffmpeg executable and the time limit for a conversion.</param>
    /// <param name="logger"></param>
    public AudioNormalizer(IOptions<AutoClipperOptions> options, ILogger<AudioNormalizer> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Create a new wav file if required.
    /// </summary>
    /// <param name="sourceFile"></param>
    /// <param name="targetSampleRate"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException">ffmpeg failed.</exception>
    /// <exception cref="TimeoutException">ffmpeg did not finish within 'NormalizeTimeoutMinutes'; it was stopped.</exception>
    public async Task<string> NormalizeAsync(string sourceFile, int targetSampleRate, CancellationToken? cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(sourceFile) ?? ".";
        var normalizedFile = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(sourceFile)}.{targetSampleRate}hz.normalized.wav");

        if (File.Exists(normalizedFile))
        {
            var sourceInfo = new FileInfo(sourceFile);
            var normalizedInfo = new FileInfo(normalizedFile);
            if (normalizedInfo.LastWriteTimeUtc >= sourceInfo.LastWriteTimeUtc)
            {
                _logger.LogDebug("Using existing normalized file {File}", normalizedFile);
                return normalizedFile;
            }
        }

        _logger.LogInformation("Normalizing audio {Source} -> {Dest}", sourceFile, normalizedFile);
        Directory.CreateDirectory(directory);

        var arguments = FfmpegArguments.Normalize(Path.GetFullPath(sourceFile), targetSampleRate, Path.GetFullPath(normalizedFile));
        var result = await ProcessRunner.RunAsync(
            _options.FFmpegPath,
            arguments,
            new ProcessRunOptions { Timeout = _options.GetNormalizeTimeout() },
            cancellationToken ?? default);
        if (result.ExitCode != 0)
        {
            _logger.LogError("ffmpeg normalization failed: {Output}", result.StandardError);
            throw new InvalidOperationException($"Failed to normalize audio: {sourceFile}");
        }
        return normalizedFile;
    }
}
