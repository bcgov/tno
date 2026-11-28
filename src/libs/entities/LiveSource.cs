using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace TNO.Entities;

/// <summary>
/// LiveSource class, provides a DB model for a capture device (e.g. a Mac Mini) that streams live audio to the API.
/// </summary>
[Table("live_source")]
public class LiveSource : BaseType<int>
{
    #region Properties
    /// <summary>
    /// get/set - SHA-256 hash (base64) of the ingest key the device sends in the X-Live-Ingest-Key header.
    /// The key itself is never stored.
    /// </summary>
    [Column("ingest_key_hash")]
    public string IngestKeyHash { get; set; } = "";

    /// <summary>
    /// get/set - The language spoken, used by speech recognition (e.g. en-CA).
    /// </summary>
    [Column("language")]
    public string Language { get; set; } = "en-CA";

    /// <summary>
    /// get/set - When the device last delivered audio.
    /// </summary>
    [Column("last_audio_on")]
    public DateTime? LastAudioOn { get; set; }

    /// <summary>
    /// get/set - Additional settings.
    /// </summary>
    [Column("settings")]
    public JsonDocument Settings { get; set; } = JsonDocument.Parse("{}");

    /// <summary>
    /// get - The events streamed by this source.
    /// </summary>
    public virtual List<LiveEvent> Events { get; } = new List<LiveEvent>();
    #endregion

    #region Constructors
    protected LiveSource() : base() { }

    public LiveSource(string name, string ingestKeyHash) : base(0, name)
    {
        this.IngestKeyHash = ingestKeyHash;
    }
    #endregion
}
