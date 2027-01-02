using TNO.Core.Storage;
using TNO.TemplateEngine;

namespace TNO.Test.AI;

/// <summary>
/// The cached image of a report section is kept in a folder named for the report. The folder
/// uses the report's name when the id and name together are a single path component, and the
/// report's id alone when they are not, so every path is below the storage folder's 'reports'.
/// </summary>
public sealed class ReportImageCachePathTest : IDisposable
{
    private const int ReportId = 7;
    private const int SectionId = 12;
    private static readonly DateTime Date = new(2026, 3, 9, 23, 30, 0, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("tno-report-image-cache-test-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("Morning Report")]
    [InlineData("Daily Summary (BC) - Week 10")]
    [InlineData("Rapport d'été & plus")]
    [InlineData("Top Stories, 1st edition")]
    [InlineData("v2.1 Premier's Office")]
    [InlineData("")]
    public void NameThatIsOnePathComponent_IsPartOfTheFolder(string reportName)
    {
        var path = ReportImageCachePath.For(ReportId, reportName, SectionId, Date, ".png");

        Assert.Equal($"reports/{ReportId}-{reportName}/image-{SectionId}-2026-03-09.png", path);
    }

    [Theory]
    [InlineData("North/South")]
    [InlineData("North\\South")]
    [InlineData("/Regional")]
    [InlineData("\\Regional")]
    [InlineData("C:\\Regional")]
    [InlineData("Budget: Update")]
    [InlineData("..")]
    [InlineData("../Regional")]
    [InlineData("Regional/..")]
    [InlineData("North..South")]
    [InlineData("To be continued...")]
    [InlineData("Name\0End")]
    public void NameThatIsNotOnePathComponent_IsLeftOutOfTheFolder(string reportName)
    {
        var path = ReportImageCachePath.For(ReportId, reportName, SectionId, Date, ".jpg");

        Assert.Equal($"reports/{ReportId}/image-{SectionId}-2026-03-09.jpg", path);
    }

    [Fact]
    public void NameThatIsMissing_GivesTheFolderOfAnEmptyName()
    {
        Assert.Equal($"reports/{ReportId}-/image-{SectionId}-2026-03-09.gif", ReportImageCachePath.For(ReportId, null, SectionId, Date, ".gif"));
    }

    [Theory]
    [InlineData(".jpg")]
    [InlineData(".png")]
    [InlineData(".bin")]
    public void FileName_HasTheSectionTheDayAndTheExtension(string extension)
    {
        var path = ReportImageCachePath.For(ReportId, "Morning Report", SectionId, new DateTime(2027, 12, 1), extension);

        Assert.Equal($"image-{SectionId}-2027-12-01{extension}", path[(path.LastIndexOf('/') + 1)..]);
    }

    [Theory]
    [InlineData("Morning Report")]
    [InlineData("Rapport d'été & plus")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("North/South")]
    [InlineData("North\\South")]
    [InlineData("/Regional")]
    [InlineData("C:\\Regional")]
    [InlineData("Budget: Update")]
    [InlineData("..")]
    [InlineData("../Regional")]
    [InlineData("Regional/..")]
    [InlineData("../../Regional")]
    [InlineData("North..South")]
    [InlineData("Name\0End")]
    public void EveryPath_ResolvesInAFolderDirectlyUnderReports(string? reportName)
    {
        var path = ReportImageCachePath.For(ReportId, reportName, SectionId, Date, ".png");

        var fullPath = StoragePath.Resolve(_root, path);

        var folder = Path.GetDirectoryName(fullPath)!;
        Assert.Equal(Path.Combine(_root, "reports"), Path.GetDirectoryName(folder));
        Assert.StartsWith($"{ReportId}", Path.GetFileName(folder));
        Assert.Equal($"image-{SectionId}-2026-03-09.png", Path.GetFileName(fullPath));
    }

    [Fact]
    public void DifferentReports_HaveDifferentFolders_WhenTheirNamesAreLeftOut()
    {
        var first = ReportImageCachePath.For(7, "North/South", SectionId, Date, ".png");
        var second = ReportImageCachePath.For(8, "North/South", SectionId, Date, ".png");

        Assert.NotEqual(first, second);
    }
}
