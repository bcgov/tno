using TNO.AI.Models;

namespace TNO.AI;

/// <summary>
/// ILocalAgentClient interface, provides a way to chat with a local AI agent (opencode) over HTTP.
/// </summary>
public interface ILocalAgentClient
{
    /// <summary>
    /// Send a chat message to the local AI agent and return the answer with its session id.
    /// Pass the session id back to ask a follow-up question in the same conversation.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="cancellationToken"></param>
    /// <returns>The answer, with the session id as the response id.</returns>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="InvalidOperationException"></exception>
    Task<AIAgentChatResponseModel> ChatAsync(LocalAgentChatRequestModel request, CancellationToken cancellationToken = default);
}
