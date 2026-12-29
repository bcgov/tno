using AwesomeAssertions;
using TNO.Services.Content;

namespace TNO.Test.Services.Ingest;

public class ContentFilePathTest : IDisposable
{
    private readonly IngestPathFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Theory]
    [InlineData("DAILY/2026-12-29/front.jpg")]
    [InlineData("/DAILY/2026-12-29/front.jpg")]
    public void LocalFilePath_ResolvesUnderVolume(string filePath)
    {
        ContentManager.ResolveLocalFilePath(_fixture.VolumePath, filePath)
            .Should().Be(Path.Combine(_fixture.VolumePath, "DAILY", "2026-12-29", "front.jpg"));
    }

    [Theory]
    [InlineData("../front.jpg")]
    [InlineData("DAILY/../../front.jpg")]
    [InlineData("//front.jpg")]
    public void LocalFilePathOutsideVolume_IsRefused(string filePath)
    {
        var act = () => ContentManager.ResolveLocalFilePath(_fixture.VolumePath, filePath);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("/remote/root", "DAILY/front.jpg", "/remote/root/DAILY/front.jpg")]
    [InlineData("/remote/root", "/DAILY/front.jpg", "/remote/root/DAILY/front.jpg")]
    [InlineData("~/", "DAILY/front.jpg", "~/DAILY/front.jpg")]
    public void RemoteFilePath_IsJoinedToLocationPath(string rootPath, string filePath, string expected)
    {
        ContentManager.CombineRemoteFilePath(rootPath, filePath).Should().Be(expected);
    }

    [Theory]
    [InlineData("../front.jpg")]
    [InlineData("DAILY/../../front.jpg")]
    [InlineData("//front.jpg")]
    [InlineData("")]
    public void RemoteFilePathOutsideLocationPath_IsRefused(string filePath)
    {
        var act = () => ContentManager.CombineRemoteFilePath("/remote/root", filePath);

        act.Should().Throw<ArgumentException>();
    }
}
