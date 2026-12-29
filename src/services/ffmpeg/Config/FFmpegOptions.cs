
using TNO.Services.Config;

namespace TNO.Services.FFmpeg.Config;

/// <summary>
/// FFmpegOptions class, configuration options for transcription service
/// </summary>
public class FFmpegOptions : ServiceOptions
{
    #region Properties
    /// <summary>
    /// get/set - A comma separated list of topics to consume.
    /// </summary>
    public string Topics { get; set; } = "";

    /// <summary>
    /// get/set - The path to the local mapped volume.
    /// </summary>
    public string VolumePath { get; set; } = "";

    /// <summary>
    /// get/set - An array of converter configuration options.
    /// </summary>
    public ConverterOptions[] Converters { get; set; } = Array.Empty<ConverterOptions>();

    /// <summary>
    /// get/set - Number of retry attempts to update content.
    /// </summary>
    public int RetryUpdateLimit { get; set; } = 6;

    /// <summary>
    /// get/set - The ffmpeg executable.
    /// </summary>
    public string FFmpegPath { get; set; } = "ffmpeg";

    /// <summary>
    /// get/set - The longest time ffmpeg may take to convert one file, in minutes. A value below 1 uses the default.
    /// </summary>
    public int ConversionTimeoutMinutes { get; set; } = DefaultConversionTimeoutMinutes;
    #endregion

    #region Constants
    /// <summary>
    /// The default for 'ConversionTimeoutMinutes'.
    /// </summary>
    public const int DefaultConversionTimeoutMinutes = 120;
    #endregion

    #region Methods
    /// <summary>
    /// The time limit for converting one file.
    /// </summary>
    /// <returns></returns>
    public TimeSpan GetConversionTimeout()
    {
        return TimeSpan.FromMinutes(ConversionTimeoutMinutes < 1 ? DefaultConversionTimeoutMinutes : ConversionTimeoutMinutes);
    }
    #endregion
}
