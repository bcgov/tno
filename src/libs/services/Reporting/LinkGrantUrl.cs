using System.Text.RegularExpressions;

namespace TNO.Services.Reporting;

/// <summary>
/// LinkGrantUrl class, adds a link grant to the links in an emailed report that open its report instance.
/// </summary>
public static class LinkGrantUrl
{
    #region Variables
    /// <summary>
    /// The name of the fragment parameter that carries the link grant token.
    /// </summary>
    public const string FragmentName = "g";
    #endregion

    #region Methods
    /// <summary>
    /// Append '#g={token}' to every URL in the body that is the subscriber app URL followed by
    /// 'report/instances/{instanceId}/view' and an optional query.
    /// A URL must start the attribute value or the text it is in, and end where the attribute value or the text ends.
    /// Every other URL and all other text are returned unchanged.
    /// </summary>
    /// <param name="body">The email body.</param>
    /// <param name="subscriberAppUrl">The subscriber app URL the report template builds its links from, with or without a trailing slash.</param>
    /// <param name="instanceId">The report instance the grant is for.</param>
    /// <param name="token">The link grant token.</param>
    /// <returns>The body with the grant added to the links for the report instance.</returns>
    public static string Apply(string body, string? subscriberAppUrl, long instanceId, string? token)
    {
        if (String.IsNullOrEmpty(body)
            || String.IsNullOrWhiteSpace(subscriberAppUrl)
            || instanceId <= 0
            || String.IsNullOrWhiteSpace(token))
            return body;

        var baseUrl = Regex.Escape(subscriberAppUrl.Trim().TrimEnd('/'));
        // The URL starts at the beginning of the text, after a quote, whitespace or the end of a tag.
        // An optional query holds no quote, whitespace, angle bracket or fragment.  The URL must then end,
        // so a longer path, an existing fragment or a URL embedded in another URL's query is not matched.
        var pattern = $@"(?<![^""'\s>]){baseUrl}/report/instances/{instanceId}/view(?:\?[^""'\s<>#]*)?(?![^""'\s<])";
        return Regex.Replace(body, pattern, match => $"{match.Value}#{FragmentName}={token}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
    }
    #endregion
}
