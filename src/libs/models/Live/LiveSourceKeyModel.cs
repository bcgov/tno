namespace TNO.API.Models.Live;

/// <summary>
/// LiveSourceKeyModel class, a live source with its new ingest key. The key is only returned once, when it is created.
/// </summary>
public class LiveSourceKeyModel
{
    public LiveSourceModel Source { get; set; } = new();

    public string IngestKey { get; set; } = "";

    public LiveSourceKeyModel() { }

    public LiveSourceKeyModel(LiveSourceModel source, string ingestKey)
    {
        this.Source = source;
        this.IngestKey = ingestKey;
    }
}
