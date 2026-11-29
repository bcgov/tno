using Microsoft.Extensions.Options;

namespace TNO.Core.Storage.Live;

/// <summary>
/// FileLiveMediaStore class, stores live media in a local folder (used when S3 is not configured).
/// </summary>
public class FileLiveMediaStore : ILiveMediaStore
{
    private readonly string _root;

    public FileLiveMediaStore(IOptions<LiveMediaOptions> options)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.FilePath)) + Path.DirectorySeparatorChar;
    }

    /// <summary>
    /// Whether the full path is inside the store's folder.
    /// </summary>
    private bool IsInStore(string path) => path.StartsWith(_root, StringComparison.Ordinal);

    private string Resolve(string key)
    {
        var path = Path.GetFullPath(Path.Combine(_root, key));
        if (!IsInStore(path)) throw new ArgumentException("Invalid key", nameof(key));
        return path;
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write to a temporary file and rename, so a reader never sees a partial object.
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        await using (var file = File.Create(temp))
        {
            await content.CopyToAsync(file, cancellationToken);
        }
        File.Move(temp, path, true);
    }

    public Task<Stream?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        // The key comes from a request, so the path is checked here as well as in Resolve before the file is opened.
        var path = Path.GetFullPath(Path.Combine(_root, key));
        if (!path.StartsWith(_root, StringComparison.Ordinal)) throw new ArgumentException("Invalid key", nameof(key));
        if (!File.Exists(path)) return Task.FromResult<Stream?>(null);
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Task.FromResult<Stream?>(stream);
    }

    public Task<IEnumerable<string>> ListAsync(string prefix, CancellationToken cancellationToken = default)
    {
        var folder = Resolve(prefix);
        if (!Directory.Exists(folder)) return Task.FromResult(Enumerable.Empty<string>());
        var keys = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".tmp", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(_root, f).Replace('\\', '/'))
            .ToArray();
        return Task.FromResult<IEnumerable<string>>(keys);
    }

    public Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        var folder = Resolve(prefix);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        return Task.CompletedTask;
    }
}
