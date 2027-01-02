namespace TNO.TemplateEngine.Charts;

/// <summary>
/// Fixed HTML shown in a report in place of a chart that could not be drawn.
/// </summary>
public static class ChartUnavailableNotice
{
    /// <summary>
    /// The notice markup: a one-cell table with inline styles only, safe for email clients.
    /// It contains no report data and no error detail.
    /// </summary>
    public const string Html =
        "<table class=\"chart-unavailable\" role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" width=\"100%\" style=\"width:100%;max-width:600px;border-collapse:separate;margin:8px 0;\">"
        + "<tr>"
        + "<td bgcolor=\"#F5F5F5\" align=\"left\" style=\"background-color:#F5F5F5;border:1px solid #8A8A8A;border-left:4px solid #6750A4;padding:12px 16px;font-family:Arial,Helvetica,sans-serif;font-size:14px;line-height:20px;color:#1F1F1F;text-align:left;\">"
        + "<strong style=\"color:#1F1F1F;\">Chart unavailable</strong><br>"
        + "This chart could not be included in this report. The rest of the report is not affected."
        + "</td>"
        + "</tr>"
        + "</table>";
}
