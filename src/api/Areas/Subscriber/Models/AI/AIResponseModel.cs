namespace TNO.API.Areas.Subscriber.Models.AI;

/// <summary>
/// AIResponseModel class, the AI agent's answer to a prompt.
/// </summary>
public class AIResponseModel
{
    /// <summary>
    /// get/set - The answer, as HTML.
    /// </summary>
    public string Text { get; set; } = "";

    /// <summary>
    /// get/set - The response id, sent back as the previous response id to ask a follow-up question.
    /// </summary>
    public string ResponseId { get; set; } = "";
}
