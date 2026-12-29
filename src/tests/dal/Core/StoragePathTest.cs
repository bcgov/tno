using AwesomeAssertions;
using TNO.Core.Storage;

namespace TNO.Test.DAL.Core;

/// <summary>
/// StoragePath: paths are resolved under the storage root, and names and remote paths are checked before they are joined.
/// </summary>
public sealed class StoragePathTest : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tno-storage-test-").FullName;
    private string Root => Path.Combine(_directory, "storage");

    public StoragePathTest() => Directory.CreateDirectory(Root);

    public void Dispose() => Directory.Delete(_directory, true);

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("nested/../../outside.txt")]
    [InlineData("../storage-other/outside.txt")]
    public void Resolve_OutsideRoot_IsRefused(string path)
    {
        var resolve = () => StoragePath.Resolve(Root, path);

        resolve.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Resolve_AbsolutePathOutsideRoot_IsRefused()
    {
        var resolve = () => StoragePath.Resolve(Root, Path.Combine(_directory, "outside.txt"));

        resolve.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Resolve_PathsUnderRoot_AreReturned()
    {
        File.WriteAllText(Path.Combine(Root, "news.txt"), "news");

        StoragePath.Resolve(Root, "news.txt").Should().Be(Path.Combine(Root, "news.txt"));
        StoragePath.Resolve(Root, "new/nested/news.txt").Should().Be(Path.Combine(Root, "new", "nested", "news.txt"));
        StoragePath.Resolve(Root, Path.Combine(Root, "news.txt")).Should().Be(Path.Combine(Root, "news.txt"));
        StoragePath.Resolve(Root, "").Should().Be(Root);
    }

    [Fact]
    public void Resolve_SymbolicLinks_AreRefused()
    {
        var target = Path.Combine(_directory, "outside");
        Directory.CreateDirectory(target);
        Directory.CreateSymbolicLink(Path.Combine(Root, "link"), target);
        File.CreateSymbolicLink(Path.Combine(Root, "dangling"), Path.Combine(target, "missing.txt"));

        var throughLink = () => StoragePath.Resolve(Root, "link/new.txt");
        var danglingLink = () => StoragePath.Resolve(Root, "dangling");

        throughLink.Should().Throw<ArgumentException>();
        danglingLink.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("news.txt")]
    [InlineData("clip 2026-12-29 (1).mp4")]
    public void FileName_SingleComponent_IsReturned(string name)
    {
        StoragePath.FileName(name).Should().Be(name);
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("..\\outside.txt")]
    [InlineData("/outside.txt")]
    [InlineData("C:\\outside.txt")]
    [InlineData("nested/file.txt")]
    [InlineData("")]
    public void FileName_WithPathParts_IsRefused(string name)
    {
        var fileName = () => StoragePath.FileName(name);

        fileName.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("news.txt")]
    [InlineData("2026/12/29/news.txt")]
    [InlineData("nested\\news.txt")]
    [InlineData("sub folder/été 日本語.mp4")]
    [InlineData("./news.txt")]
    [InlineData(".hidden/news.txt")]
    [InlineData("volume..1/news..txt")]
    [InlineData("nested/")]
    public void IsSafeRelative_RelativePathBelowItsLocation_IsAccepted(string path)
    {
        StoragePath.IsSafeRelative(path).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void IsSafeRelative_Empty_IsRefused(string? path)
    {
        StoragePath.IsSafeRelative(path).Should().BeFalse();
    }

    [Theory]
    [InlineData("/news.txt")]
    [InlineData("\\news.txt")]
    [InlineData("\\\\server\\share\\news.txt")]
    [InlineData("C:\\news.txt")]
    [InlineData("c:/news.txt")]
    [InlineData("C:news.txt")]
    public void IsSafeRelative_Rooted_IsRefused(string path)
    {
        StoragePath.IsSafeRelative(path).Should().BeFalse();
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../news.txt")]
    [InlineData("..\\news.txt")]
    [InlineData("nested/../news.txt")]
    [InlineData("nested\\..\\news.txt")]
    [InlineData("nested/..")]
    public void IsSafeRelative_ParentSegment_IsRefused(string path)
    {
        StoragePath.IsSafeRelative(path).Should().BeFalse();
    }

    [Theory]
    [InlineData("news\n.txt")]
    [InlineData("news\r.txt")]
    [InlineData("news\t.txt")]
    [InlineData("news\0.txt")]
    [InlineData("news\u007F.txt")]
    [InlineData("news\u0085.txt")]
    public void IsSafeRelative_ControlCharacter_IsRefused(string path)
    {
        StoragePath.IsSafeRelative(path).Should().BeFalse();
    }
}
