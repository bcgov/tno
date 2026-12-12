namespace TNO.Core.Storage.Live;

/// <summary>
/// ILiveMediaStore interface, stores live event audio segments and playlists.
/// Keys are relative paths such as '12/1732812345.ts'.
/// </summary>
public interface ILiveMediaStore
{
    /// <summary>
    /// Write the object, replacing any existing one.
    /// </summary>
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read the object, or null when it does not exist.
    /// </summary>
    Task<Stream?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// The keys under the prefix.
    /// </summary>
    Task<IEnumerable<string>> ListAsync(string prefix, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete every object under the prefix.
    /// </summary>
    Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken = default);
}
