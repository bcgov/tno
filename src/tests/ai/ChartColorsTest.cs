using System.Text.Json;
using Microsoft.Extensions.Logging;
using TNO.API.Models.Charts;

namespace TNO.Test.AI;

/// <summary>
/// The chart colour helpers return JSON fragments built by the serializer, a sentiment marker for
/// colours that follow each value's sentiment, and read the palette back from the marker or from the
/// sentiment colour script text that stored chart data may hold.
/// </summary>
public class ChartColorsTest
{
    #region Fixtures
    /// <summary>
    /// The sentiment colour script fragment exactly as the chart colour helper wrote it, for the
    /// three colours given.
    /// </summary>
    private static string SentimentScriptFragment(string positive, string neutral, string negative)
    {
        return "\"(ctx,options) => {{ " +
            "const index = ctx.dataIndex; " +
            "const value = ctx.dataset.data[index]; " +
            $"if (typeof value === 'number') return value === null ? null : value > 0 ? '{positive}' : value === 0 ? '{neutral}' : '{negative}'; " +
            "}}\"";
    }

    /// <summary>
    /// The string value of the fragment, as a dataset colour holds it once the JSON is read.
    /// </summary>
    private static string SentimentScriptValue(string positive, string neutral, string negative)
    {
        return JsonSerializer.Deserialize<string>(SentimentScriptFragment(positive, neutral, negative))!;
    }

    private sealed class WarningLogger : ILogger
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }
    #endregion

    #region Sentiment marker
    [Fact]
    public void SentimentMarker_IsAJsonString()
    {
        var fragment = ChartColors.GetSentimentColorScript(["#0a0", "rgb(200, 200, 0)", "red"]);

        Assert.Equal("\"mmi:sentiment:v1|#0a0|rgb(200, 200, 0)|red\"", fragment);
        using var document = JsonDocument.Parse(fragment);
        Assert.Equal(JsonValueKind.String, document.RootElement.ValueKind);
    }

    [Fact]
    public void SentimentMarker_RoundTrips()
    {
        var fragment = ChartColors.GetSentimentColorScript(["#0a0", "hsla(60, 100%, 40%, 0.5)", "#a00"]);
        var value = JsonSerializer.Deserialize<string>(fragment);

        Assert.True(ChartColors.TryParseSentiment(value, out var palette));
        Assert.Equal(new ChartColors.SentimentPalette("#0a0", "hsla(60, 100%, 40%, 0.5)", "#a00"), palette);
        Assert.Equal(value, ChartColors.ToMarker(palette));
    }

    [Fact]
    public void SentimentMarker_MissingColours_UseTheDefaults()
    {
        Assert.Equal("\"mmi:sentiment:v1|green|gold|red\"", ChartColors.GetSentimentColorScript(null));
        Assert.Equal("\"mmi:sentiment:v1|green|gold|red\"", ChartColors.GetSentimentColorScript([]));
        Assert.Equal("\"mmi:sentiment:v1|blue|gold|red\"", ChartColors.GetSentimentColorScript(["blue"]));
    }

    [Theory]
    [InlineData("blue", "not a colour", "red")]
    [InlineData("blue", "gold", "")]
    [InlineData("b'lue", "gold", "red")]
    [InlineData("blue|x", "gold", "red")]
    [InlineData("blue\"", "gold", "red")]
    public void SentimentMarker_UnsupportedColour_UsesTheDefaultsAndWarns(string positive, string neutral, string negative)
    {
        var logger = new WarningLogger();

        var fragment = ChartColors.GetSentimentColorScript([positive, neutral, negative], logger);

        Assert.Equal("\"mmi:sentiment:v1|green|gold|red\"", fragment);
        Assert.Single(logger.Warnings);
    }

    [Fact]
    public void SentimentDatasetValue_ReturnsTheMarker()
    {
        var fragment = ChartColors.GetColors(["#0a0", "#aa0", "#a00"], -1, "", "Average Sentiment", "sentiment");
        Assert.Equal("\"mmi:sentiment:v1|#0a0|#aa0|#a00\"", fragment);
    }
    #endregion

    #region Reading a palette
    [Theory]
    [InlineData("green", "gold", "red")]
    [InlineData("#00ff00", "#ffd700cc", "#f00")]
    [InlineData("rgb(0,128,0)", "rgba(255, 215, 0, 0.8)", "hsl(0 100% 50% / 0.9)")]
    public void SentimentScript_ReadsItsThreeColours(string positive, string neutral, string negative)
    {
        Assert.True(ChartColors.TryParseSentiment(SentimentScriptValue(positive, neutral, negative), out var palette));
        Assert.Equal(new ChartColors.SentimentPalette(positive, neutral, negative), palette);
    }

    [Fact]
    public void SentimentScript_AndMarker_GiveTheSameColours()
    {
        var values = new double?[] { 2, 0, -1, null, 0.5 };
        Assert.True(ChartColors.TryParseSentiment(SentimentScriptValue("green", "gold", "red"), out var script));
        Assert.True(ChartColors.TryParseSentiment("mmi:sentiment:v1|green|gold|red", out var marker));

        Assert.Equal(ChartColors.Expand(marker, values), ChartColors.Expand(script, values));
    }

    [Fact]
    public void SentimentScript_WithAnUnsupportedColour_IsNotRead()
    {
        Assert.False(ChartColors.TryParseSentiment(SentimentScriptValue("green", "not a colour", "red"), out var palette));
        Assert.Null(palette);
    }

    [Fact]
    public void SentimentScript_WithOtherText_IsNotRead()
    {
        var value = SentimentScriptValue("green", "gold", "red");

        Assert.False(ChartColors.TryParseSentiment(value + " ", out _));
        Assert.False(ChartColors.TryParseSentiment(" " + value, out _));
        Assert.False(ChartColors.TryParseSentiment(value + "\n", out _));
        Assert.False(ChartColors.TryParseSentiment(value.Replace("ctx.dataIndex", "ctx.index"), out _));
        Assert.False(ChartColors.TryParseSentiment(value.Replace("value > 0", "value >= 0"), out _));
        // The fragment with its quotes is not the string value.
        Assert.False(ChartColors.TryParseSentiment(SentimentScriptFragment("green", "gold", "red"), out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("green")]
    [InlineData("mmi:sentiment:v1|green|gold")]
    [InlineData("mmi:sentiment:v1|green|gold|red|blue")]
    [InlineData("mmi:sentiment:v1|green||red")]
    [InlineData("mmi:sentiment:v1|green|gold|not a colour")]
    [InlineData("mmi:sentiment:v2|green|gold|red")]
    [InlineData("MMI:SENTIMENT:V1|green|gold|red")]
    [InlineData(" mmi:sentiment:v1|green|gold|red")]
    [InlineData("(ctx,options) => 'green'")]
    public void OtherText_IsNotASentimentPalette(string? text)
    {
        Assert.False(ChartColors.TryParseSentiment(text, out var palette));
        Assert.Null(palette);
    }
    #endregion

    #region Expand
    [Fact]
    public void Expand_GivesEachValueTheColourOfItsSentiment()
    {
        var palette = new ChartColors.SentimentPalette("p", "n", "x");

        var colors = ChartColors.Expand(palette, [3, 0.1, 0, -0.1, -4, null]);

        Assert.Equal(["p", "p", "n", "x", "x", "n"], colors);
    }

    [Fact]
    public void Expand_NoValues_GivesNoColours()
    {
        Assert.Empty(ChartColors.Expand(ChartColors.DefaultSentimentPalette, []));
    }
    #endregion

    #region Colour lists
    [Theory]
    [InlineData("green")]
    [InlineData("Transparent")]
    [InlineData("#abc")]
    [InlineData("#AABBCCDD")]
    [InlineData("rgb(1,2,3)")]
    [InlineData("rgba(1, 2, 3, 0.5)")]
    [InlineData("hsl(120 50% 50%)")]
    [InlineData("hsla(120, 50%, 50%, .5)")]
    [InlineData("hsl(120 50% 50% / 0.5)")]
    public void IsValidColor_AcceptsColours(string color)
    {
        Assert.True(ChartColors.IsValidColor(color));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("green ")]
    [InlineData("dark green")]
    [InlineData("#ab")]
    [InlineData("#abcdef012")]
    [InlineData("#ghi")]
    [InlineData("rgb(1,2,3")]
    [InlineData("rgb(a,b,c)")]
    [InlineData("RGB(1,2,3)")]
    [InlineData("cmyk(1,2,3,4)")]
    [InlineData("rgb(1,2,3);")]
    [InlineData("\"green\"")]
    [InlineData("'green'")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcde")]
    public void IsValidColor_RefusesOtherText(string? color)
    {
        Assert.False(ChartColors.IsValidColor(color));
    }

    [Fact]
    public void IsValidColor_RefusesMoreThan64Characters()
    {
        var color = "rgba(" + new string('1', 58) + ")";
        Assert.Equal(64, color.Length);
        Assert.True(ChartColors.IsValidColor(color));
        Assert.False(ChartColors.IsValidColor("rgba(" + new string('1', 59) + ")"));
    }

    [Fact]
    public void ColourList_PicksByIndex_OrReturnsEveryColour()
    {
        string[] colors = ["#111", "rgb(1, 2, 3)", "blue"];

        Assert.Equal("""["#111"]""", ChartColors.GetColors(colors, 0, "source", "a", "count"));
        Assert.Equal("""["blue"]""", ChartColors.GetColors(colors, 2, "source", "a", "count"));
        Assert.Equal("""["#111"]""", ChartColors.GetColors(colors, 3, "source", "a", "count"));
        Assert.Equal("""["#111","rgb(1, 2, 3)","blue"]""", ChartColors.GetColors(colors, -1, "source", "a", "count"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ColourList_WithAnUnsupportedValue_IsNullAndWarns(int index)
    {
        var logger = new WarningLogger();

        var fragment = ChartColors.GetColors(["#111", "a\"b", "blue"], index, "source", "a", "count", logger);

        Assert.Equal("null", fragment);
        Assert.Single(logger.Warnings);
    }

    [Theory]
    [InlineData("Positive", "#0a0")]
    [InlineData("Neutral", "#aa0")]
    [InlineData("Negative", "#a00")]
    [InlineData("1", "#0a0")]
    [InlineData("0", "#aa0")]
    [InlineData("-1", "#a00")]
    [InlineData("Some \"quoted\" name", "#0a0")]
    public void SentimentDatasets_PickTheColourOfTheirSentiment(string datasetName, string expected)
    {
        var fragment = ChartColors.GetColors(["#0a0", "#aa0", "#a00"], 0, "sentiment", datasetName, "count");

        Assert.Equal(JsonSerializer.Serialize(new[] { expected }), fragment);
    }

    [Fact]
    public void SentimentDatasets_WithAnUnsupportedColour_UseTheDefaultsAndWarn()
    {
        var logger = new WarningLogger();

        var fragment = ChartColors.GetColors(["#0a0", "x'y", "#a00"], 0, "sentimentSimple", "Negative", "count", logger);

        Assert.Equal("""["red"]""", fragment);
        Assert.Single(logger.Warnings);
    }

    [Theory]
    [InlineData("source", "a\"b", "count", 0)]
    [InlineData("source", "a\"b", "count", -1)]
    [InlineData("sentiment", "a\"b", "count", 0)]
    [InlineData("sentimentSimple", "\\\"", "count", 0)]
    [InlineData("", "a\"b", "sentiment", 0)]
    public void Fragments_AreValidJson_ForNamesWithQuotes(string dataset, string datasetName, string datasetValueProp, int index)
    {
        string[][] lists = [["#111", "#222"], ["a\"b", "#222"], [], ["\"]}"]];
        foreach (var colors in lists)
        {
            var fragment = ChartColors.GetColors(colors, index, dataset, datasetName, datasetValueProp);
            Assert.NotNull(fragment);
            using var document = JsonDocument.Parse(fragment);
        }
    }
    #endregion
}
