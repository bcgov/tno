namespace TNO.AI.Prompts;

/// <summary>
/// AIChatInstructions class, provides the instructions given to the agent at the start of a chat conversation.
/// </summary>
public static class AIChatInstructions
{
    #region Variables
    private const string ResourceName = "TNO.AI.Prompts.chat-instructions.md";
    private static readonly Lazy<string> _default = new(() =>
    {
        using var stream = typeof(AIChatInstructions).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });
    private static readonly TimeZoneInfo _pacific = FindPacific();
    #endregion

    #region Methods
    private static TimeZoneInfo FindPacific()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Vancouver"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
    }

    /// <summary>
    /// The chat instructions with the current date filled in.
    /// </summary>
    /// <param name="instructions">Instructions to use instead of the built-in ones. They may contain the {today} placeholder.</param>
    /// <param name="now">The current time, defaults to now.</param>
    /// <returns></returns>
    public static string Build(string? instructions = null, DateTimeOffset? now = null)
    {
        var today = TimeZoneInfo.ConvertTime(now ?? DateTimeOffset.UtcNow, _pacific);
        var text = String.IsNullOrWhiteSpace(instructions) ? _default.Value : instructions;
        return text.Replace("{today}", today.ToString("dddd, MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture));
    }
    #endregion
}
