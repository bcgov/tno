using System.Globalization;
using TNO.Core.Storage;

namespace TNO.TemplateEngine;

/// <summary>
/// ReportImageCachePath static class, provides the place under the storage folder where a
/// report keeps the cached image of a section.
/// </summary>
public static class ReportImageCachePath
{
    #region Methods
    /// <summary>
    /// Get the path of a section's cached image, relative to the storage folder. The folder is
    /// named for the report's id and name when together they are a single path component, and
    /// for the report's id alone when they are not.
    /// </summary>
    /// <param name="reportId">The report's id.</param>
    /// <param name="reportName">The report's name.</param>
    /// <param name="sectionId">The section's id.</param>
    /// <param name="date">The day the image was fetched.</param>
    /// <param name="extension">The file extension for the image's content type, with its leading dot.</param>
    /// <returns>The relative path, with '/' between its parts.</returns>
    public static string For(int reportId, string? reportName, int sectionId, DateTime date, string extension)
    {
        var id = reportId.ToString(CultureInfo.InvariantCulture);
        return String.Create(CultureInfo.InvariantCulture, $"reports/{Folder(id, reportName)}/image-{sectionId}-{date:yyyy-MM-dd}{extension}");
    }

    private static string Folder(string reportId, string? reportName)
    {
        var folder = $"{reportId}-{reportName}";
        try
        {
            return StoragePath.FileName(folder);
        }
        catch (ArgumentException)
        {
            // The id and name together are not one path component.
            return reportId;
        }
    }
    #endregion
}
