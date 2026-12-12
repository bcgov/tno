namespace TNO.AI.Models;

/// <summary>
/// LocalAgentChatRequestModel class, a message in a conversation with a local AI agent (opencode).
/// </summary>
public class LocalAgentChatRequestModel
{
    #region Properties
    /// <summary>
    /// get/set - The base URL of the local agent's HTTP API (i.e. http://agent:4096).
    /// </summary>
    public Uri Url { get; set; } = default!;

    /// <summary>
    /// get/set - The password for the local agent's Basic authentication (user 'opencode'). Empty sends no credentials.
    /// </summary>
    public string Password { get; set; } = "";

    /// <summary>
    /// get/set - The name of the agent a new session uses. Empty uses the local agent's default agent.
    /// </summary>
    public string AgentName { get; set; } = "";

    /// <summary>
    /// get/set - How long one chat message may take, from the first request to the answer.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(180);

    /// <summary>
    /// get/set - The user's message.
    /// </summary>
    public string Prompt { get; set; } = "";

    /// <summary>
    /// get/set - Instructions given to a new session. Ignored when continuing a conversation, as the session already has them.
    /// </summary>
    public string? Instructions { get; set; }

    /// <summary>
    /// get/set - The session id of the conversation to continue. Empty starts a new conversation.
    /// </summary>
    public string? SessionId { get; set; }
    #endregion
}
