using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using TNO.API.Areas.Editor.Controllers;
using TNO.API.Areas.Editor.Models.Storage;
using TNO.API.Config;
using TNO.API.Helpers;
using TNO.Core.Storage;
using TNO.Core.Storage.Configuration;
using TNO.DAL.Config;
using TNO.DAL.Services;
using Xunit;

namespace TNO.Test.API;

/// <summary>
/// The editor storage models and controller keep every path under the storage root.
/// StoragePath itself is tested in src/tests/dal/Core/StoragePathTest.cs.
/// </summary>
public class StoragePathTest : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tno-storage-test-").FullName;
    private string Root => Path.Combine(_directory, "storage");

    public StoragePathTest() => Directory.CreateDirectory(Root);

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("nested/../../outside.txt")]
    [InlineData("../storage-other/outside.txt")]
    public void ItemModel_OutsideRoot_IsRefused(string path)
    {
        Assert.Throws<ArgumentException>(() => new ItemModel(Root, path, true));
    }

    [Fact]
    public void ItemModel_FileUnderRoot_IsDescribed()
    {
        var file = Path.Combine(Root, "news.txt");
        File.WriteAllText(file, "news");
        var model = new ItemModel(Root, "news.txt", true);
        Assert.Equal("news.txt", model.Name);
        Assert.Equal(4, model.Size);
        Assert.False(model.IsDirectory);
    }

    private StorageController Controller() => new(
        Mock.Of<IConnectionHelper>(), Options.Create(new StorageOptions { UploadPath = Root }),
        Options.Create(new ApiOptions()), Mock.Of<IFileReferenceService>(),
        Mock.Of<ILogger<StorageController>>(), Options.Create(new S3Options()), Mock.Of<IS3StorageService>());

    [Theory]
    [InlineData("../", "outside.txt")]
    [InlineData("", "../outside.txt")]
    [InlineData("", "..\\outside.txt")]
    public async Task Upload_OutsideRoot_IsRefusedBeforeAnyFileIsCreated(string path, string name)
    {
        using var stream = new MemoryStream([1, 2, 3]);
        var file = new FormFile(stream, 0, stream.Length, "file", name);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => Controller().Upload(null, path, [file]));
        Assert.Empty(Directory.GetFiles(_directory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Upload_CreatesFileWithinNewNestedDirectory()
    {
        using var stream = new MemoryStream([1, 2, 3]);
        var file = new FormFile(stream, 0, stream.Length, "file", "news.txt");
        await Controller().Upload(null, "new/nested", [file]);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(Root, "new", "nested", "news.txt")));
    }

    [Fact]
    public void Move_OutsideRoot_IsRefusedAndTheSourceIsKept()
    {
        File.WriteAllText(Path.Combine(Root, "news.txt"), "news");
        Assert.Throws<ArgumentException>(() => Controller().Move(null, "news.txt", "../outside.txt"));
        Assert.True(File.Exists(Path.Combine(Root, "news.txt")));
        Assert.False(File.Exists(Path.Combine(_directory, "outside.txt")));
    }

    public void Dispose() => Directory.Delete(_directory, true);
}
