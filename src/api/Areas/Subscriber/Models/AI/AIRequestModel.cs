namespace TNO.API.Areas.Subscriber.Models.AI;

/// <summary>
/// AIRequestModel class, model for AI analysis requests.
/// </summary>
public class AIRequestModel
{
    /// <summary>
    /// get/set - The prompt to send to the AI agent.
    /// </summary>
    public string Prompt { get; set; } = "";

    /// <summary>
    /// get/set - The response id of the previous answer, to ask a follow-up question in the same conversation.
    /// Empty starts a new conversation.
    /// </summary>
    public string? PreviousResponseId { get; set; }
}
