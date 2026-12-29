using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TNO.Core.Exceptions;
using TNO.Services.FileMonitor;
using TNO.Services.FileMonitor.Config;

namespace TNO.Test.Services.Ingest;

public class FileMonitorIngestPathTest : IDisposable
{
    private readonly IngestPathFixture _fixture = new();
    private readonly FileMonitorAction _action;

    public FileMonitorIngestPathTest()
    {
        _action = new FileMonitorAction(new Mock<IApiService>().Object,
            Options.Create(new FileMonitorOptions { VolumePath = _fixture.VolumePath, TimeZone = "UTC" }),
            NullLogger<FileMonitorAction>.Instance);
    }

    public void Dispose() => _fixture.Dispose();

    [Theory]
    [InlineData("papers", "papers/DAILY")]
    [InlineData("/papers/", "papers/DAILY")]
    [InlineData("", "DAILY")]
    public void ValidDestination_ResolvesUnderVolume(string destinationPath, string expectedPrefix)
    {
        var before = DateTime.UtcNow;
        var ingest = IngestPathFixture.CreateIngest(destinationPath);

        var outputPath = _action.GetOutputPath(ingest);

        IngestPathFixture.PossibleDates(before).Select(date => Path.Combine(_fixture.VolumePath, expectedPrefix, date) + "/")
            .Should().Contain(outputPath);
    }

    [Theory]
    [InlineData("../papers")]
    [InlineData("papers/../../other")]
    [InlineData("//papers")]
    public void DestinationOutsideVolume_IsRefused(string destinationPath)
    {
        var ingest = IngestPathFixture.CreateIngest(destinationPath);

        var act = () => _action.GetOutputPath(ingest);

        act.Should().Throw<ConfigurationException>();
    }

    [Theory]
    [InlineData("/remote/root", "daily", "/remote/root/daily")]
    [InlineData("/remote/root", "/daily", "/remote/root/daily")]
    [InlineData("/remote/root", null, "/remote/root")]
    public void ValidRemoteSubPath_IsJoinedToConnectionPath(string rootPath, string? subPath, string expected)
    {
        var ingest = IngestPathFixture.CreateIngest("papers", subPath);

        FileMonitorAction.CombineRemotePath(ingest, rootPath, subPath).Should().Be(expected);
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("daily/../../other")]
    [InlineData("//other")]
    public void RemoteSubPathOutsideConnectionPath_IsRefused(string subPath)
    {
        var ingest = IngestPathFixture.CreateIngest("papers", subPath);

        var act = () => FileMonitorAction.CombineRemotePath(ingest, "/remote/root", subPath);

        act.Should().Throw<ConfigurationException>();
    }
}
