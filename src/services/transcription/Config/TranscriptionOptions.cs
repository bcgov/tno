
using TNO.Services.Config;

namespace TNO.Services.Transcription.Config;

/// <summary>
/// TranscriptionOptions class, configuration options for transcription service
/// </summary>
public class TranscriptionOptions : ServiceOptions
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
    /// get/set - region for speech account.
    /// </summary>
    public string AzureRegion { get; set; } = "";

    /// <summary>
    /// get/set - key for speech account access.
    /// </summary>
    public string AzureCognitiveServicesKey { get; set; } = "";

    /// <summary>
    /// get/set - Whether to only accept messages from Kafka that include work orders.
    /// </summary>
    public bool AcceptOnlyWorkOrders { get; set; } = true;

    /// <summary>
    /// get/set - An array of file extensions to convert to audio format (i.e. mp4, mov).
    /// </summary>
    public string[] ConvertToAudio { get; set; } = Array.Empty<string>();

    /// <summary>
    /// get/set - Ignore any content that was indexed before this day offset.
    /// </summary>
    public int? IgnoreContentPublishedBeforeOffset { get; set; }

    /// <summary>
    /// get/set - old TNO content tag
    /// </summary>
    public string OldTnoContentTagName { get; set; } = "";

    /// <summary>
    /// get/set - The ffmpeg executable.
    /// </summary>
    public string FFmpegPath { get; set; } = "ffmpeg";

    /// <summary>
    /// get/set - The longest time ffmpeg may take to extract the audio of one file, in minutes. A value below 1 uses the default.
    /// </summary>
    public int AudioExtractionTimeoutMinutes { get; set; } = DefaultAudioExtractionTimeoutMinutes;
    #endregion

    #region Constants
    /// <summary>
    /// The default for 'AudioExtractionTimeoutMinutes'.
    /// </summary>
    public const int DefaultAudioExtractionTimeoutMinutes = 120;
    #endregion

    #region Methods
    /// <summary>
    /// The time limit for extracting the audio of one file.
    /// </summary>
    /// <returns></returns>
    public TimeSpan GetAudioExtractionTimeout()
    {
        return TimeSpan.FromMinutes(AudioExtractionTimeoutMinutes < 1 ? DefaultAudioExtractionTimeoutMinutes : AudioExtractionTimeoutMinutes);
    }
    #endregion
}
