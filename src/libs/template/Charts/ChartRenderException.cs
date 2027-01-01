using System.Net;
using System.Text;
using System.Text.Json;

namespace TNO.TemplateEngine.Charts;

/// <summary>
/// ChartRenderException class, thrown when the Charts API does not return an image for a chart.
/// </summary>
public class ChartRenderException : Exception
{
    #region Variables
    /// <summary>
    /// The most characters kept of the reason the Charts API gave.
    /// </summary>
    public const int MaxDetailLength = 300;
    #endregion

    #region Properties
    /// <summary>
    /// get - The status the Charts API answered with, or null when it gave no answer.
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// get - The reason the Charts API gave for not drawing the chart, or null when it gave none.
    /// It has no control characters and is at most <see cref="MaxDetailLength"/> characters.
    /// </summary>
    public string? Detail { get; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a ChartRenderException object, initializes with specified parameters.
    /// </summary>
    /// <param name="statusCode">The status the Charts API answered with, or null when it gave no answer.</param>
    /// <param name="innerException">The failure of the request, when there was no answer.</param>
    /// <param name="detail">The reason the Charts API gave for not drawing the chart.</param>
    public ChartRenderException(HttpStatusCode? statusCode, Exception? innerException = null, string? detail = null)
        : base(CreateMessage(statusCode), innerException)
    {
        this.StatusCode = statusCode;
        this.Detail = CleanDetail(detail);
    }
    #endregion

    #region Methods
    /// <summary>
    /// Create the exception for an answer of the Charts API that is not an image. The reason is
    /// read only from an answer with status 400 whose body is a JSON object with a string 'error'.
    /// </summary>
    /// <param name="statusCode">The status the Charts API answered with.</param>
    /// <param name="body">The body of the answer.</param>
    /// <returns>The exception to throw.</returns>
    public static ChartRenderException FromAnswer(HttpStatusCode statusCode, string? body)
    {
        return new ChartRenderException(statusCode, detail: statusCode == HttpStatusCode.BadRequest ? ReadError(body) : null);
    }

    private static string CreateMessage(HttpStatusCode? statusCode)
    {
        return statusCode.HasValue
            ? $"The Charts API did not return an image (status {(int)statusCode.Value})."
            : "The Charts API did not answer the request for an image.";
    }

    private static string? ReadError(string? body)
    {
        if (String.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Remove control characters and keep at most <see cref="MaxDetailLength"/> characters.
    /// </summary>
    private static string? CleanDetail(string? detail)
    {
        if (String.IsNullOrEmpty(detail)) return null;

        var builder = new StringBuilder(Math.Min(detail.Length, MaxDetailLength));
        foreach (var character in detail)
        {
            if (Char.IsControl(character)) continue;
            if (builder.Length == 0 && Char.IsWhiteSpace(character)) continue;
            if (builder.Length == MaxDetailLength) break;
            builder.Append(character);
        }

        // Half of a character pair is not kept at the end.
        if (builder.Length > 0 && Char.IsHighSurrogate(builder[^1])) builder.Length--;

        var cleaned = builder.ToString().TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }
    #endregion
}
