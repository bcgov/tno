using System.Globalization;
using System.Text;

namespace TNO.Core.Live;

/// <summary>
/// LiveKeywordMatcher static class, finds keywords in live transcript text.
/// Rules: case- and accent-insensitive, punctuation ignored, whole words or phrases only, no stemming,
/// and any one keyword of a group triggers the group.
/// The subscriber app implements the same rules (findKeywordMatches.ts); both are tested against
/// src/libs/core/Live/keyword-match-vectors.json.
/// </summary>
public static class LiveKeywordMatcher
{
    /// <summary>
    /// Normalize text for matching: lower case, accents removed, every run of characters that are not
    /// letters or digits replaced by a single space, padded with a space at each end.
    /// </summary>
    /// <param name="text"></param>
    /// <returns></returns>
    public static string Normalize(string? text)
    {
        if (String.IsNullOrWhiteSpace(text)) return " ";
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length + 2);
        builder.Append(' ');
        var lastWasSpace = true;
        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            if (Char.IsLetterOrDigit(c))
            {
                builder.Append(Char.ToLowerInvariant(c));
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');
                lastWasSpace = true;
            }
        }
        if (!lastWasSpace) builder.Append(' ');
        return builder.ToString();
    }

    /// <summary>
    /// Find the first keyword in the text.
    /// </summary>
    /// <param name="text"></param>
    /// <param name="keywords"></param>
    /// <returns>The matching keyword as entered, or null.</returns>
    public static string? FindFirst(string? text, IEnumerable<string> keywords)
    {
        var normalized = Normalize(text);
        if (normalized.Length <= 1) return null;
        foreach (var keyword in keywords)
        {
            var term = Normalize(keyword);
            if (term.Length <= 2) continue; // empty or punctuation only
            if (normalized.Contains(term, StringComparison.Ordinal)) return keyword;
        }
        return null;
    }

    /// <summary>
    /// Find each group with a keyword in the text.
    /// </summary>
    /// <param name="text"></param>
    /// <param name="groups">Group id and its keywords.</param>
    /// <returns></returns>
    public static IEnumerable<LiveKeywordMatch> Match(string? text, IEnumerable<(int GroupId, IEnumerable<string> Keywords)> groups)
    {
        foreach (var (groupId, keywords) in groups)
        {
            var keyword = FindFirst(text, keywords);
            if (keyword != null) yield return new LiveKeywordMatch(groupId, keyword);
        }
    }

    /// <summary>
    /// The part of the text around the keyword, at most 'maxLength' characters, cut at word boundaries and marked with '…' where it was shortened.
    /// When the keyword cannot be located in the raw text, the end of the text is returned.
    /// </summary>
    /// <param name="text"></param>
    /// <param name="keyword"></param>
    /// <param name="maxLength"></param>
    /// <returns></returns>
    public static string Excerpt(string text, string keyword, int maxLength = 400)
    {
        text = text.Trim();
        if (text.Length <= maxLength) return text;

        var index = text.LastIndexOf(keyword.Trim(), StringComparison.OrdinalIgnoreCase);
        // Place the keyword two thirds of the way through the excerpt; what was said before it gives context.
        var center = index >= 0 ? index + keyword.Length / 2 : text.Length;
        var start = Math.Max(0, Math.Min(center - maxLength * 2 / 3, text.Length - maxLength));
        var end = Math.Min(text.Length, start + maxLength);
        if (start > 0)
        {
            var space = text.IndexOf(' ', start);
            if (space >= 0 && space < end) start = space + 1;
        }
        if (end < text.Length)
        {
            var space = text.LastIndexOf(' ', end - 1, end - start);
            if (space > start) end = space;
        }
        return $"{(start > 0 ? "… " : "")}{text[start..end]}{(end < text.Length ? " …" : "")}";
    }
}
