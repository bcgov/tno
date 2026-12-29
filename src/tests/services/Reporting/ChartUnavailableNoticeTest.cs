using System.Text.RegularExpressions;
using TNO.TemplateEngine.Charts;

namespace TNO.Test.Services.Reporting;

/// <summary>
/// The chart-unavailable notice is fixed, email-safe markup.
/// </summary>
public class ChartUnavailableNoticeTest
{
    [Fact]
    public void Html_ContainsTheHeading()
    {
        Assert.Contains("Chart unavailable", ChartUnavailableNotice.Html);
    }

    [Fact]
    public void Html_IsOneTableWithTheNoticeClass()
    {
        Assert.Single(Regex.Matches(ChartUnavailableNotice.Html, "<table"));
        Assert.Contains("chart-unavailable", ChartUnavailableNotice.Html);
    }

    [Theory]
    [InlineData("<style")]
    [InlineData("<script")]
    [InlineData("<img")]
    [InlineData("href")]
    [InlineData("url(")]
    public void Html_ContainsOnlyInlineContent(string value)
    {
        Assert.DoesNotContain(value, ChartUnavailableNotice.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Html_HasBalancedAngleBrackets()
    {
        var html = ChartUnavailableNotice.Html;
        Assert.Equal(html.Count(c => c == '<'), html.Count(c => c == '>'));
    }
}
