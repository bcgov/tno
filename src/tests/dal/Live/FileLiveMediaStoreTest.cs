using AwesomeAssertions;
using Microsoft.Extensions.Options;
using TNO.Core.Storage.Live;

namespace TNO.Test.DAL.Live;

/// <summary>
/// FileLiveMediaStore: keys resolve inside the store's folder only.
/// </summary>
public sealed class FileLiveMediaStoreTest : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"live-store-{Guid.NewGuid():N}");
    private readonly FileLiveMediaStore _store;

    public FileLiveMediaStoreTest()
    {
        _store = new FileLiveMediaStore(Options.Create(new LiveMediaOptions { FilePath = Path.Combine(_folder, "media") }));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public async Task GetAsync_ReturnsAStoredObject()
    {
        await _store.PutAsync("live/1/0.ts", new MemoryStream(new byte[] { 1, 2, 3 }), "video/mp2t");

        await using var stream = await _store.GetAsync("live/1/0.ts");

        stream.Should().NotBeNull();
        stream!.Length.Should().Be(3);
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("../media-other/secret.txt")]
    [InlineData("live/../../secret.txt")]
    public async Task GetAsync_RejectsAKeyOutsideTheStore(string key)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "media-other"));
        await File.WriteAllTextAsync(Path.Combine(_folder, "secret.txt"), "secret");
        await File.WriteAllTextAsync(Path.Combine(_folder, "media-other", "secret.txt"), "secret");

        var act = () => _store.GetAsync(key);

        await act.Should().ThrowAsync<ArgumentException>();
    }
}
