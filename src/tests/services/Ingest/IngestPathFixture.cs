using System.Text.Json;
using TNO.API.Areas.Services.Models.Ingest;

namespace TNO.Test.Services.Ingest;

/// <summary>
/// Builds ingest configurations and a temporary volume for the ingest storage path tests.
/// </summary>
internal sealed class IngestPathFixture : IDisposable
{
    public string VolumePath { get; } = Path.Combine(Path.GetTempPath(), $"tno-ingest-path-{Guid.NewGuid():N}");

    public IngestPathFixture()
    {
        Directory.CreateDirectory(this.VolumePath);
    }

    /// <summary>
    /// An ingest whose destination connection has the specified 'path' and whose own configuration has the specified 'path'.
    /// </summary>
    public static IngestModel CreateIngest(string? destinationPath, string? ingestPath = null, string sourceCode = "DAILY")
    {
        return new IngestModel
        {
            Name = "Daily images",
            Source = new SourceModel { Code = sourceCode },
            Configuration = ToConfiguration(ingestPath),
            SourceConnection = new ConnectionModel { Configuration = ToConfiguration("/remote/root") },
            DestinationConnection = new ConnectionModel { Configuration = ToConfiguration(destinationPath) },
        };
    }

    /// <summary>
    /// The dates the date segment of a path may have while a test runs, in UTC.
    /// </summary>
    public static string[] PossibleDates(DateTime before)
    {
        return [before.ToString("yyyy-MM-dd"), DateTime.UtcNow.ToString("yyyy-MM-dd")];
    }

    public void Dispose()
    {
        if (Directory.Exists(this.VolumePath)) Directory.Delete(this.VolumePath, true);
    }

    private static Dictionary<string, object> ToConfiguration(string? path)
    {
        // Deserialize as the API does: configuration values arrive as JsonElements.
        var json = path == null ? "{}" : JsonSerializer.Serialize(new Dictionary<string, string> { ["path"] = path });
        return JsonSerializer.Deserialize<Dictionary<string, object>>(json)!;
    }
}
