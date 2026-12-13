namespace TNO.AI.Models;

/// <summary>
/// AIAgentChatRequestModel class, a message in a conversation with a Foundry agent.
/// </summary>
public class AIAgentChatRequestModel : AIAgentRequestModel
{
    #region Properties
    /// <summary>
    /// get/set - Instructions sent as a developer message with the first message of a conversation.
    /// Ignored when continuing a conversation, as the earlier messages already carry them.
    /// </summary>
    public string? Instructions { get; set; }

    /// <summary>
    /// get/set - The id of the previous response, to continue that conversation. Empty starts a new conversation.
    /// </summary>
    public string? PreviousResponseId { get; set; }
    #endregion
}
