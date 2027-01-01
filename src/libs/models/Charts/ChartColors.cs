using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace TNO.API.Models.Charts;

/// <summary>
/// ChartColors static class, provides the colours Chart.js datasets use. Shared by the Razor chart
/// templates and the aggregation chart data so that both produce the same output.
/// Every value returned is a JSON fragment built by the serializer. A dataset whose colours follow
/// the sentiment of each value carries a sentiment marker, a JSON string in the form
/// <c>mmi:sentiment:v1|positive|neutral|negative</c>, which the report engine and the browser
/// expand into one colour per value.
/// </summary>
public static class ChartColors
{
    #region Variables
    /// <summary>
    /// The prefix of a sentiment marker.
    /// </summary>
    public const string SentimentMarkerPrefix = "mmi:sentiment:v1|";

    /// <summary>
    /// The palette used when a sentiment palette is missing or holds a colour that is not valid.
    /// </summary>
    public static readonly SentimentPalette DefaultSentimentPalette = new("green", "gold", "red");

    private const int MaxColorLength = 64;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex NamedColor = new(@"\A[A-Za-z]{1,30}\z", RegexOptions.CultureInvariant, MatchTimeout);
    private static readonly Regex HexColor = new(@"\A#[0-9A-Fa-f]{3,8}\z", RegexOptions.CultureInvariant, MatchTimeout);
    private static readonly Regex FunctionColor = new(@"\A(?:rgb|rgba|hsl|hsla)\([0-9., %/]*\)\z", RegexOptions.CultureInvariant, MatchTimeout);

    /// <summary>
    /// The sentiment colour script text that stored chart data may hold, matched exactly with its
    /// three colours captured. It is read as text for its colours only.
    /// </summary>
    private static readonly Regex SentimentScript = new(
        @"\A" +
        Regex.Escape("(ctx,options) => {{ const index = ctx.dataIndex; const value = ctx.dataset.data[index]; if (typeof value === 'number') return value === null ? null : value > 0 ? '") +
        "(?<positive>[^'\r\n]{1,64})" +
        Regex.Escape("' : value === 0 ? '") +
        "(?<neutral>[^'\r\n]{1,64})" +
        Regex.Escape("' : '") +
        "(?<negative>[^'\r\n]{1,64})" +
        Regex.Escape("'; }}") +
        @"\z",
        RegexOptions.CultureInvariant,
        MatchTimeout);
    #endregion

    #region Methods
    /// <summary>
    /// Provides a sentiment marker as a JSON string, so that each value in the dataset is given the
    /// colour of its sentiment. When any of the first three colours is not valid the default
    /// palette is used and a warning is logged.
    /// </summary>
    /// <param name="colors">The positive, neutral and negative colours.</param>
    /// <param name="logger">Receives a warning when a colour is not valid.</param>
    /// <returns>A JSON string fragment.</returns>
    public static string GetSentimentColorScript(string[]? colors, ILogger? logger = null)
    {
        var palette = new SentimentPalette(
            colors?.Length > 0 ? colors[0] : DefaultSentimentPalette.Positive,
            colors?.Length > 1 ? colors[1] : DefaultSentimentPalette.Neutral,
            colors?.Length > 2 ? colors[2] : DefaultSentimentPalette.Negative);
        return JsonSerializer.Serialize(ToMarker(ValidPalette(palette, logger)));
    }

    /// <summary>
    /// Extract the color for the specified dataset, or base the color the sentiment value.
    /// </summary>
    /// <param name="colors"></param>
    /// <param name="index">If -1 it will return all colours in the array.</param>
    /// <param name="dataset"></param>
    /// <param name="datasetName"></param>
    /// <param name="datasetValueProp"></param>
    /// <param name="logger">Receives a warning when a colour is not valid.</param>
    /// <returns>A JSON fragment.</returns>
    public static string? GetColors(string[]? colors, int index, string dataset, string datasetName, string datasetValueProp, ILogger? logger = null)
    {
        if (dataset == "" && datasetValueProp == "sentiment")
        {
            return GetSentimentColorScript(colors, logger);
        }

        if (dataset == "sentiment" || dataset == "sentimentSimple")
        {
            // A chart with a dataset for each sentiment should choose the color associated with the sentiment value.
            var palette = colors == null || colors.Length < 3
                ? DefaultSentimentPalette
                : ValidPalette(new SentimentPalette(colors[0], colors[1], colors[2]), logger);

            string color;
            if (int.TryParse(datasetName, out int value))
                color = value > 0 ? palette.Positive : value == 0 ? palette.Neutral : palette.Negative;
            else
            {
                color = datasetName switch
                {
                    "Positive" => palette.Positive,
                    "Neutral" => palette.Neutral,
                    "Negative" => palette.Negative,
                    _ => palette.Positive,
                };
            }
            return JsonSerializer.Serialize(new[] { color });
        }

        // An empty list is the same as no list. Chart.js draws a colour it cannot find in black, so
        // the chart is given no colour and keeps the ones Chart.js picks, as the chart editor does.
        if (colors == null || colors.Length == 0) return "null";

        // A list with a colour that is not valid gives no colour, so Chart.js picks them.
        if (!colors.All(IsValidColor))
        {
            (logger ?? NullLogger.Instance).LogWarning("Chart colour list contains a value that is not a colour, the chart colours are left unset");
            return "null";
        }

        // This will return a colour for each value in the dataset.
        if (index < 0) return JsonSerializer.Serialize(colors);

        // Use the index of the dataset to pick the colour.
        var length = colors.Length;
        var position = index < length ? index : index % length;
        return JsonSerializer.Serialize(new[] { colors[position] });
    }

    /// <summary>
    /// Determine whether the value is a colour: a name, a hex value, or an rgb, rgba, hsl or hsla
    /// function of numbers, of at most 64 characters.
    /// </summary>
    /// <param name="color"></param>
    /// <returns></returns>
    public static bool IsValidColor([NotNullWhen(true)] string? color)
    {
        if (String.IsNullOrEmpty(color) || color.Length > MaxColorLength) return false;
        return NamedColor.IsMatch(color) || HexColor.IsMatch(color) || FunctionColor.IsMatch(color);
    }

    /// <summary>
    /// Read the sentiment palette from a sentiment marker, or from the sentiment colour script text
    /// that stored chart data may hold. The text is the string value, not its JSON fragment.
    /// Each of the three colours must be valid.
    /// </summary>
    /// <param name="text">The string value of a dataset colour.</param>
    /// <param name="palette">The palette when the text is recognised.</param>
    /// <returns>True when the text is a sentiment marker or the sentiment colour script.</returns>
    public static bool TryParseSentiment(string? text, [NotNullWhen(true)] out SentimentPalette? palette)
    {
        palette = null;
        if (String.IsNullOrEmpty(text)) return false;

        if (text.StartsWith(SentimentMarkerPrefix, StringComparison.Ordinal))
        {
            var parts = text[SentimentMarkerPrefix.Length..].Split('|');
            if (parts.Length != 3) return false;
            return TryCreate(parts[0], parts[1], parts[2], out palette);
        }

        Match match;
        try
        {
            match = SentimentScript.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        if (!match.Success) return false;
        return TryCreate(match.Groups["positive"].Value, match.Groups["neutral"].Value, match.Groups["negative"].Value, out palette);
    }

    /// <summary>
    /// Give each value the colour of its sentiment: above zero positive, zero neutral, below zero
    /// negative, and no value neutral.
    /// </summary>
    /// <param name="palette"></param>
    /// <param name="values"></param>
    /// <returns>One colour for each value.</returns>
    public static string[] Expand(SentimentPalette palette, IEnumerable<double?> values)
    {
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(values);
        return values.Select(v => v == null ? palette.Neutral : v > 0 ? palette.Positive : v == 0 ? palette.Neutral : palette.Negative).ToArray();
    }

    /// <summary>
    /// Create the sentiment marker for the palette.
    /// </summary>
    /// <param name="palette"></param>
    /// <returns>The marker text, not its JSON fragment.</returns>
    public static string ToMarker(SentimentPalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        return $"{SentimentMarkerPrefix}{palette.Positive}|{palette.Neutral}|{palette.Negative}";
    }

    private static bool TryCreate(string positive, string neutral, string negative, [NotNullWhen(true)] out SentimentPalette? palette)
    {
        palette = IsValidColor(positive) && IsValidColor(neutral) && IsValidColor(negative)
            ? new SentimentPalette(positive, neutral, negative)
            : null;
        return palette != null;
    }

    private static SentimentPalette ValidPalette(SentimentPalette palette, ILogger? logger)
    {
        if (IsValidColor(palette.Positive) && IsValidColor(palette.Neutral) && IsValidColor(palette.Negative)) return palette;
        (logger ?? NullLogger.Instance).LogWarning("Chart sentiment palette contains a value that is not a colour, the default sentiment colours are used");
        return DefaultSentimentPalette;
    }
    #endregion

    /// <summary>
    /// The colours of positive, neutral and negative sentiment values.
    /// </summary>
    /// <param name="Positive"></param>
    /// <param name="Neutral"></param>
    /// <param name="Negative"></param>
    public sealed record SentimentPalette(string Positive, string Neutral, string Negative);
}
