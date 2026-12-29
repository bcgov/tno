using TNO.Services.Config;

namespace TNO.Services.LiveTranscription.Config;

/// <summary>
/// LiveTranscriptionOptions class, configures the live-transcription service.
/// </summary>
public class LiveTranscriptionOptions : ServiceOptions
{
    #region Properties
    /// <summary>
    /// get/set - The topics with live audio messages.
    /// </summary>
    public string Topics { get; set; } = "live-audio";

    /// <summary>
    /// get/set - The speech recognizer: 'Azure' (Azure Speech) or 'Vosk' (offline, for local development without an Azure key).
    /// </summary>
    public string Recognizer { get; set; } = "Azure";

    /// <summary>
    /// get/set - The Azure Speech region.
    /// </summary>
    public string AzureRegion { get; set; } = "";

    /// <summary>
    /// get/set - The Azure Speech key.
    /// </summary>
    public string AzureCognitiveServicesKey { get; set; } = "";

    /// <summary>
    /// get/set - The folder of the Vosk model.
    /// </summary>
    public string VoskModelPath { get; set; } = "/vosk/model";

    /// <summary>
    /// get/set - The language when the live source does not specify one.
    /// </summary>
    public string DefaultLanguage { get; set; } = "en-CA";

    /// <summary>
    /// get/set - Segments received longer ago than this are not transcribed (the service fell behind); they are still played and recorded.
    /// </summary>
    public int MaxLagSeconds { get; set; } = 60;

    /// <summary>
    /// get/set - The event is stopped when no audio arrives for this long.
    /// </summary>
    public int SilenceTimeoutSeconds { get; set; } = 600;

    /// <summary>
    /// get/set - The event is stopped when it has been live for this long.
    /// </summary>
    public int MaxDurationMinutes { get; set; } = 720;

    /// <summary>
    /// get/set - The least time between interim (partial) transcript messages for an event.
    /// </summary>
    public int InterimIntervalMs { get; set; } = 1000;

    /// <summary>
    /// get/set - How many segments the live playlist holds.
    /// </summary>
    public int PlaylistWindowSize { get; set; } = 6;

    /// <summary>
    /// get/set - Whether to save the recording and transcript as content when the event ends.
    /// </summary>
    public bool SaveContent { get; set; } = true;

    /// <summary>
    /// get/set - The content status of saved recordings (e.g. 'Draft', 'Publish').
    /// </summary>
    public string ContentStatus { get; set; } = "Draft";

    /// <summary>
    /// get/set - Delete an event's audio segments once its replay period ends.
    /// </summary>
    public bool DeleteExpiredMedia { get; set; } = true;

    /// <summary>
    /// get/set - A folder for temporary files.
    /// </summary>
    public string TempPath { get; set; } = "/tmp/live-transcription";

    /// <summary>
    /// get/set - The ffmpeg executable.
    /// </summary>
    public string FFmpegPath { get; set; } = "ffmpeg";

    /// <summary>
    /// get/set - The ffprobe executable.
    /// </summary>
    public string FFprobePath { get; set; } = "ffprobe";

    /// <summary>
    /// get/set - The longest time ffmpeg may take to decode one audio segment, in seconds. A value below 1 uses the default.
    /// </summary>
    public int SegmentDecodeTimeoutSeconds { get; set; } = DefaultSegmentDecodeTimeoutSeconds;

    /// <summary>
    /// get/set - The longest time ffmpeg may take to build the recording of an event, in minutes. A value below 1 uses the default.
    /// </summary>
    public int RecordingTimeoutMinutes { get; set; } = DefaultRecordingTimeoutMinutes;
    #endregion

    #region Constants
    /// <summary>
    /// The default for 'SegmentDecodeTimeoutSeconds'.
    /// </summary>
    public const int DefaultSegmentDecodeTimeoutSeconds = 120;

    /// <summary>
    /// The default for 'RecordingTimeoutMinutes'.
    /// </summary>
    public const int DefaultRecordingTimeoutMinutes = 60;
    #endregion

    #region Methods
    /// <summary>
    /// The time limit for decoding one audio segment.
    /// </summary>
    /// <returns></returns>
    public TimeSpan GetSegmentDecodeTimeout()
    {
        return TimeSpan.FromSeconds(SegmentDecodeTimeoutSeconds < 1 ? DefaultSegmentDecodeTimeoutSeconds : SegmentDecodeTimeoutSeconds);
    }

    /// <summary>
    /// The time limit for building the recording of an event.
    /// </summary>
    /// <returns></returns>
    public TimeSpan GetRecordingTimeout()
    {
        return TimeSpan.FromMinutes(RecordingTimeoutMinutes < 1 ? DefaultRecordingTimeoutMinutes : RecordingTimeoutMinutes);
    }
    #endregion
}
