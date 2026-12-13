namespace TNO.Core.Live;

/// <summary>
/// LiveKeywordMatch record, the first keyword of a group found in a piece of text.
/// </summary>
/// <param name="GroupId">The keyword group.</param>
/// <param name="Keyword">The keyword as the user entered it.</param>
public record LiveKeywordMatch(int GroupId, string Keyword);
