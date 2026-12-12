using TNO.Entities;

namespace TNO.DAL.Services;

public interface ILiveSourceService : IBaseService<LiveSource, int>
{
    /// <summary>
    /// All live sources, ordered by name.
    /// </summary>
    IEnumerable<LiveSource> FindAll();

    /// <summary>
    /// The enabled live source with the specified ingest key hash.
    /// </summary>
    LiveSource? FindByIngestKeyHash(string ingestKeyHash);

    /// <summary>
    /// Record when the source last delivered audio, without changing its version.
    /// </summary>
    Task UpdateLastAudioOnAsync(int id, DateTime lastAudioOn);
}
