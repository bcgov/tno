namespace TNO.API.Models.Live;

/// <summary>
/// LiveSourceModel class, a capture device that streams live audio. The ingest key hash is never returned.
/// </summary>
public class LiveSourceModel : BaseTypeWithAuditColumnsModel<int>
{
    #region Properties
    public string Language { get; set; } = "en-CA";

    public DateTime? LastAudioOn { get; set; }
    #endregion

    #region Constructors
    public LiveSourceModel() { }

    public LiveSourceModel(Entities.LiveSource entity) : base(entity)
    {
        this.Language = entity.Language;
        this.LastAudioOn = entity.LastAudioOn;
    }
    #endregion
}
