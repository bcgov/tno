using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using TNO.TemplateEngine.Charts;

namespace TNO.Test.Services.Reporting;

/// <summary>
/// A chart that could not be drawn has the chart-unavailable notice put in its place. Report
/// templates are stored text, so the image element that holds the chart is found however its
/// attributes are written.
/// </summary>
public class ChartImageSlotTest
{
    const string Uid = "[[chart-10-2]]";
    const string Before = "<h2>Coverage</h2><p>Stories this week, 5 > 3.</p>";
    const string After = "<p>It's the end of the section.</p>";

    private static int Count(string text, string value) => Regex.Matches(text, Regex.Escape(value)).Count;

    [Fact]
    public void ImageElement_IsReplacedByTheNotice()
    {
        var body = $"{Before}<img alt=\"Coverage by source\" src=\"{Uid}\" />{After}";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out var outsideImageElements);

        Assert.Equal(Before + ChartUnavailableNotice.Html + After, result);
        Assert.Equal(0, outsideImageElements);
    }

    [Theory]
    [InlineData("<img src=\"[[chart-10-2]]\" alt=\"Coverage by source\">")]
    [InlineData("<img alt='Coverage by source' src='[[chart-10-2]]' />")]
    [InlineData("<img alt=Coverage src=[[chart-10-2]]>")]
    [InlineData("<img src=[[chart-10-2]] alt=Coverage />")]
    [InlineData("<img src=[[chart-10-2]]>")]
    [InlineData("<IMG ALT=\"Coverage by source\" SRC=\"[[chart-10-2]]\">")]
    [InlineData("<img alt = \"Coverage by source\" src = \"[[chart-10-2]]\" >")]
    [InlineData("<img\n  alt=\"Coverage by source\"\n  src=\"[[chart-10-2]]\"\n/>")]
    [InlineData("<img class=\"chart\" width=\"600\" style=\"max-width:100%;\" src=\"[[chart-10-2]]\" alt=\"Coverage by source\" data-section=\"10\">")]
    [InlineData("<img alt=\"Stories > 10 by source\" src=\"[[chart-10-2]]\" />")]
    [InlineData("<img alt='Stories > 10 by source' src='[[chart-10-2]]' />")]
    [InlineData("<img src=\"[[chart-10-2]]\" alt=\"Stories > 10 by source\" title='Sources > 5'>")]
    [InlineData("<img alt=\"The editor's picks\" src=\"[[chart-10-2]]\">")]
    [InlineData("<img alt='The \"top\" sources' src='[[chart-10-2]]'>")]
    [InlineData("<img alt=\"\" src=\"[[chart-10-2]]\">")]
    [InlineData("<img hidden src=\"[[chart-10-2]]\">")]
    [InlineData("<img/src=\"[[chart-10-2]]\"/>")]
    public void ImageElement_HoweverItsAttributesAreWritten_IsReplacedWhole(string element)
    {
        var result = ChartImageSlot.ReplaceWithNotice(Before + element + After, Uid, out var outsideImageElements);

        Assert.Equal(Before + ChartUnavailableNotice.Html + After, result);
        Assert.Equal(0, outsideImageElements);
    }

    [Fact]
    public void AnApostropheInAnUnquotedValue_IsPartOfThatValue()
    {
        var body = $"{Before}<img alt=Today's src={Uid}>{After}";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out _);

        Assert.Equal(Before + ChartUnavailableNotice.Html + After, result);
    }

    [Fact]
    public void OtherImages_AreKept()
    {
        var logo = "<img alt=\"Logo\" src=\"data:image/png;base64,AAAA\">";
        var otherChart = "<img alt=\"Tone > 0\" src=\"[[chart-10-3]]\">";
        var body = $"{logo}{Before}<img alt=\"Coverage\" src=\"{Uid}\">{otherChart}{After}";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out _);

        Assert.Equal(logo + Before + ChartUnavailableNotice.Html + otherChart + After, result);
    }

    [Fact]
    public void EachImageElementOfTheChart_IsReplaced()
    {
        var body = $"<img src=\"{Uid}\">{Before}<img alt='Coverage' src='{Uid}'>{After}";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out var outsideImageElements);

        Assert.Equal(ChartUnavailableNotice.Html + Before + ChartUnavailableNotice.Html + After, result);
        Assert.Equal(0, outsideImageElements);
    }

    [Fact]
    public void ReportWithoutTheChart_IsReturnedUnchanged()
    {
        var body = $"{Before}<img alt=\"Coverage\" src=\"[[chart-10-3]]\">{After}";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out var outsideImageElements);

        Assert.Same(body, result);
        Assert.Equal(0, outsideImageElements);
    }

    [Theory]
    [InlineData("<td background=\"[[chart-10-2]]\">Coverage</td>")]
    [InlineData("<input type=\"image\" alt=\"Coverage\" src=\"[[chart-10-2]]\">")]
    [InlineData("<p>[[chart-10-2]]</p>")]
    [InlineData("<imgx src=\"[[chart-10-2]]\">")]
    public void UidOutsideAnImageElement_BecomesATransparentImage(string markup)
    {
        var result = ChartImageSlot.ReplaceWithNotice(Before + markup + After, Uid, out var outsideImageElements);

        Assert.Equal(Before + markup.Replace(Uid, ChartImageSlot.TransparentImage) + After, result);
        Assert.Equal(1, outsideImageElements);
        Assert.DoesNotContain("chart-unavailable", result);
    }

    [Fact]
    public void ImageElementThatIsNeverClosed_BecomesATransparentImage()
    {
        var body = $"{Before}<img alt=\"Coverage\" src=\"{Uid}\"";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out var outsideImageElements);

        Assert.Equal($"{Before}<img alt=\"Coverage\" src=\"{ChartImageSlot.TransparentImage}\"", result);
        Assert.Equal(1, outsideImageElements);
    }

    [Fact]
    public void UidInsideAndOutsideAnImageElement_LeavesNoUid()
    {
        var body = $"{Before}<img alt=\"Coverage\" src=\"{Uid}\"><a title=\"{Uid}\">Coverage</a>{After}";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out var outsideImageElements);

        Assert.Equal($"{Before}{ChartUnavailableNotice.Html}<a title=\"{ChartImageSlot.TransparentImage}\">Coverage</a>{After}", result);
        Assert.Equal(1, outsideImageElements);
        Assert.DoesNotContain(Uid, result);
    }

    [Fact]
    public void LongReport_HasTheNoticeOnceInTheChartsPlace()
    {
        // A report that already holds many drawn charts, each a long data URI.
        var drawn = new StringBuilder();
        var image = new string('A', 20_000);
        for (var i = 0; i < 200; i++) drawn.Append("<p>Section ").Append(i).Append("</p><img alt=\"Chart > ").Append(i).Append("\" src=\"data:image/png;base64,").Append(image).Append("\">");
        var body = $"{drawn}<img alt=\"Coverage\" src=\"{Uid}\">{After}";

        var result = ChartImageSlot.ReplaceWithNotice(body, Uid, out var outsideImageElements);

        Assert.Equal(drawn + ChartUnavailableNotice.Html + After, result);
        Assert.Equal(1, Count(result, "chart-unavailable"));
        Assert.Equal(0, outsideImageElements);
    }

    [Fact]
    public void TransparentImage_IsAOnePixelPng()
    {
        const string prefix = "data:image/png;base64,";
        Assert.StartsWith(prefix, ChartImageSlot.TransparentImage);

        var png = Convert.FromBase64String(ChartImageSlot.TransparentImage[prefix.Length..]);

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)));
        // Colour type 6 is red, green, blue and alpha.
        Assert.Equal(6, png[25]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Uid_IsRequired(string? uid)
    {
        Assert.ThrowsAny<ArgumentException>(() => ChartImageSlot.ReplaceWithNotice("<p></p>", uid!, out _));
    }
}
