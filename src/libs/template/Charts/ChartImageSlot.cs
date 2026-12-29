using System.Text;
using System.Text.RegularExpressions;

namespace TNO.TemplateEngine.Charts;

/// <summary>
/// ChartImageSlot static class, finds the place a chart has in a generated report. A report
/// template writes a chart's uid where the chart belongs, normally as the 'src' of an image
/// element, and the report engine fills that place once the chart is drawn.
/// </summary>
public static partial class ChartImageSlot
{
    #region Variables
    /// <summary>
    /// A transparent image of one pixel, as a data URI.
    /// </summary>
    public const string TransparentImage = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR42mNgAAIAAAUAAen63NgAAAAASUVORK5CYII=";

    /// <summary>
    /// The longest a search for the next image element may take.
    /// </summary>
    private const int MatchTimeoutMilliseconds = 2000;

    /// <summary>
    /// One whole image element. Templates are stored text, so the attributes are read the way a
    /// browser reads them: in any order, with a value in double quotes, in single quotes or in
    /// none, and with a quoted value free to contain '&gt;'. A quote only opens a value directly
    /// after '='. Each part is matched once and never revisited.
    /// </summary>
    [GeneratedRegex(
        """<img(?=[\s/>])(?>(?>[^>"'=]+|=\s*"[^"]*"|=\s*'[^']*'|[="'])*)>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        MatchTimeoutMilliseconds)]
    private static partial Regex ImageElement();
    #endregion

    #region Methods
    /// <summary>
    /// Put the chart-unavailable notice in place of each image element that holds the chart's uid.
    /// The whole element is replaced, so none of its attributes remain. A uid found anywhere
    /// else is replaced with a transparent image, so that no uid is left in the report.
    /// </summary>
    /// <param name="body">The generated report.</param>
    /// <param name="uid">The chart's uid.</param>
    /// <param name="outsideImageElements">How many times the uid was found outside an image element and replaced with a transparent image.</param>
    /// <returns>The report with the notice in the chart's place.</returns>
    public static string ReplaceWithNotice(string body, string uid, out int outsideImageElements)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentException.ThrowIfNullOrEmpty(uid);

        outsideImageElements = 0;
        if (!body.Contains(uid, StringComparison.Ordinal)) return body;

        StringBuilder? builder = null;
        var position = 0;
        try
        {
            foreach (var match in ImageElement().EnumerateMatches(body))
            {
                if (body.AsSpan(match.Index, match.Length).IndexOf(uid, StringComparison.Ordinal) < 0) continue;

                builder ??= new StringBuilder(body.Length + ChartUnavailableNotice.Html.Length);
                builder.Append(body, position, match.Index - position).Append(ChartUnavailableNotice.Html);
                position = match.Index + match.Length;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // The elements found so far keep their notice, the rest of the report is handled below.
        }

        var result = builder == null ? body : builder.Append(body, position, body.Length - position).ToString();

        outsideImageElements = Count(result, uid);
        return outsideImageElements == 0 ? result : result.Replace(uid, TransparentImage, StringComparison.Ordinal);
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        var offset = 0;
        while ((offset = text.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += value.Length;
        }
        return count;
    }
    #endregion
}
