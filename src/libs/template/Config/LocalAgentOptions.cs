namespace TNO.TemplateEngine.Config;

/// <summary>
/// LocalAgentOptions class, configures a local AI agent (opencode) for the subscriber AI chat.
/// When the URL is set the chat uses the local agent instead of the Azure AI Foundry agent.
/// </summary>
public class LocalAgentOptions
{
    #region Properties
    /// <summary>
    /// get/set - The base URL of the local agent's HTTP API (i.e. http://agent:4096). Leave empty to use the Azure AI Foundry agent.
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// get/set - The password for the local agent's Basic authentication (user 'opencode').
    /// </summary>
    public string Password { get; set; } = "";

    /// <summary>
    /// get/set - The name of the agent a new session uses. Empty uses the local agent's default agent.
    /// </summary>
    public string AgentName { get; set; } = "";

    /// <summary>
    /// get/set - How many seconds one chat message may take before the agent is interrupted.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 180;
    #endregion
}
