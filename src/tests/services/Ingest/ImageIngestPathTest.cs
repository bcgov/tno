using System.IO.Compression;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TNO.Core.Exceptions;
using TNO.Services.Image;
using TNO.Services.Image.Config;

namespace TNO.Test.Services.Ingest;

public class ImageIngestPathTest : IDisposable
{
    private readonly IngestPathFixture _fixture = new();
    private readonly ImageAction _action;

    public ImageIngestPathTest()
    {
        _action = new ImageAction(new Mock<IApiService>().Object,
            Options.Create(new ImageOptions { VolumePath = _fixture.VolumePath, TimeZone = "UTC" }),
            NullLogger<ImageAction>.Instance);
    }

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void ArchiveEntryOutsideOutputDirectory_IsNotWritten()
    {
        var outputPath = Directory.CreateDirectory(Path.Combine(_fixture.VolumePath, "output")).FullName;
        var archivePath = CreateArchive(Path.Combine(_fixture.VolumePath, "images.zip"),
            "front.jpg", Path.Combine("..", "outside.jpg"), "back.jpg");

        _action.UnzipFile(archivePath, outputPath);

        File.Exists(Path.Combine(_fixture.VolumePath, "outside.jpg")).Should().BeFalse();
        Directory.GetFiles(outputPath).Select(Path.GetFileName).Should().BeEquivalentTo("front.jpg", "back.jpg");
    }

    [Fact]
    public void NormalArchive_ExtractsEveryEntry()
    {
        var outputPath = Directory.CreateDirectory(Path.Combine(_fixture.VolumePath, "output")).FullName;
        var archivePath = CreateArchive(Path.Combine(_fixture.VolumePath, "images.zip"), "front.jpg", "back.jpg");

        _action.UnzipFile(archivePath, outputPath, deleteZip: true);

        Directory.GetFiles(outputPath).Select(Path.GetFileName).Should().BeEquivalentTo("front.jpg", "back.jpg");
        File.ReadAllText(Path.Combine(outputPath, "front.jpg")).Should().Be("front.jpg");
        File.Exists(archivePath).Should().BeFalse();
    }

    [Theory]
    [InlineData("images", "images/DAILY")]
    [InlineData("/images/", "images/DAILY")]
    [InlineData("", "DAILY")]
    public void ValidDestination_ResolvesUnderVolume(string destinationPath, string expectedPrefix)
    {
        var before = DateTime.UtcNow;
        var ingest = IngestPathFixture.CreateIngest(destinationPath);

        var outputPath = _action.GetOutputPath(ingest);
        var relativePath = _action.GetDestinationPath(ingest);

        IngestPathFixture.PossibleDates(before).Select(date => Path.Combine(_fixture.VolumePath, expectedPrefix, date) + "/")
            .Should().Contain(outputPath);
        IngestPathFixture.PossibleDates(before).Select(date => $"{expectedPrefix}/{date}/").Should().Contain(relativePath);
    }

    [Theory]
    [InlineData("../images")]
    [InlineData("images/../../other")]
    [InlineData("//images")]
    public void DestinationOutsideVolume_IsRefused(string destinationPath)
    {
        var ingest = IngestPathFixture.CreateIngest(destinationPath);

        var act = () => _action.GetOutputPath(ingest);

        act.Should().Throw<ConfigurationException>();
    }

    [Theory]
    [InlineData("/remote/root", "daily/<date>", "/remote/root/daily/<date>")]
    [InlineData("/remote/root", "/daily", "/remote/root/daily")]
    [InlineData("~/root", null, "~/root")]
    public void ValidRemoteSubPath_IsJoinedToConnectionPath(string rootPath, string? subPath, string expected)
    {
        var ingest = IngestPathFixture.CreateIngest("images", subPath);

        ImageAction.CombineRemotePath(ingest, rootPath, subPath).Should().Be(expected);
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("daily/../../other")]
    [InlineData("//other")]
    public void RemoteSubPathOutsideConnectionPath_IsRefused(string subPath)
    {
        var ingest = IngestPathFixture.CreateIngest("images", subPath);

        var act = () => ImageAction.CombineRemotePath(ingest, "/remote/root", subPath);

        act.Should().Throw<ConfigurationException>();
    }

    private static string CreateArchive(string path, params string[] entryNames)
    {
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var name in entryNames)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(Path.GetFileName(name));
            }
        }
        return path;
    }
}
