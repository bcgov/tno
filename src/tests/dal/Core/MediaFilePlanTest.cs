using AwesomeAssertions;
using TNO.Core.Processes;

namespace TNO.Test.DAL.Core;

/// <summary>
/// MediaFilePlan: stored paths are resolved under the storage root, and outputs are written beside their source with a new extension.
/// </summary>
public sealed class MediaFilePlanTest : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tno-media-plan-test-").FullName;
    private string Root => Path.Combine(_directory, "storage");

    public MediaFilePlanTest() => Directory.CreateDirectory(Root);

    public void Dispose() => Directory.Delete(_directory, true);

    [Theory]
    [InlineData("radio/evening news.mp4")]
    [InlineData("/radio/evening news.mp4")]
    public void Resolve_StoredPath_IsUnderRoot(string storedPath)
    {
        var path = MediaFilePlan.Resolve(Root, storedPath);

        path.Should().Be(Path.Combine(Root, "radio", "evening news.mp4"));
    }

    [Theory]
    [InlineData("../outside.mp4")]
    [InlineData("radio/../../outside.mp4")]
    [InlineData("../storage-other/outside.mp4")]
    public void Resolve_OutsideRoot_IsRefused(string storedPath)
    {
        var resolve = () => MediaFilePlan.Resolve(Root, storedPath);

        resolve.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("/")]
    [InlineData("radio/..")]
    public void Resolve_PathNamingNoFile_IsRefused(string? storedPath)
    {
        var resolve = () => MediaFilePlan.Resolve(Root, storedPath);

        resolve.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("evening news.mov", ".mp4", "evening news.mp4")]
    [InlineData("evening.mov.mov", ".mp4", "evening.mov.mp4")]
    [InlineData("evening", ".wav", "evening.wav")]
    [InlineData("evening.mov", ".M4A", "evening.M4A")]
    public void OutputFor_ReplacesLastExtension(string name, string extension, string expected)
    {
        var output = MediaFilePlan.OutputFor(Path.Combine(Root, name), extension);

        output.Should().Be(Path.Combine(Root, expected));
    }

    [Theory]
    [InlineData("mp4")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData(".mp4\n")]
    [InlineData(".mp4 ")]
    [InlineData("..mp4")]
    [InlineData(".mp/4")]
    [InlineData(".abcdefghijk")]
    [InlineData(".mp4.wav")]
    public void OutputFor_UnsupportedExtension_IsRefused(string extension)
    {
        var plan = () => MediaFilePlan.OutputFor(Path.Combine(Root, "evening.mov"), extension);

        plan.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void OutputFor_SameAsInput_IsRefused()
    {
        var plan = () => MediaFilePlan.OutputFor(Path.Combine(Root, "evening.mp4"), ".mp4");

        plan.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void OutputFor_RelativeInput_IsRefused()
    {
        var plan = () => MediaFilePlan.OutputFor("radio/evening.mov", ".mp4");

        plan.Should().Throw<ArgumentException>();
    }
}
