namespace TNO.AI.Models;

/// <summary>
/// AIAgentChatResponseModel class, the agent's answer to a chat message.
/// </summary>
public class AIAgentChatResponseModel
{
    #region Properties
    /// <summary>
    /// get/set - The answer text.
    /// </summary>
    public string Text { get; set; } = "";

    /// <summary>
    /// get/set - The response id, sent back as the previous response id to ask a follow-up question.
    /// </summary>
    public string ResponseId { get; set; } = "";
    #endregion
}
