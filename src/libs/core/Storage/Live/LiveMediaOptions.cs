namespace TNO.Core.Storage.Live;

/// <summary>
/// LiveMediaOptions class, configures where live event audio segments and playlists are stored.
/// When 'LiveMedia:S3' is configured objects are stored in S3; otherwise in a local folder that the
/// API and the live-transcription service share (the local Docker volume).
/// </summary>
public class LiveMediaOptions
{
    /// <summary>
    /// get/set - The folder used when S3 is not configured.
    /// </summary>
    public string FilePath { get; set; } = "/data/live";

    /// <summary>
    /// get/set - Prefix of every object key in S3.
    /// </summary>
    public string S3Prefix { get; set; } = "live";
}
