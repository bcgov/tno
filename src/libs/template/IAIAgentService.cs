using TNO.AI.Models;

namespace TNO.TemplateEngine;

/// <summary>
/// IAIAgentService interface, provides a way to interact with the configured Azure AI Foundry agent.
/// </summary>
public interface IAIAgentService
{
    /// <summary>
    /// Send a prompt to the Azure AI Foundry agent and return the text response.
    /// </summary>
    /// <param name="agentName">Name of the Foundry agent to invoke.</param>
    /// <param name="projectEndpoint">Azure AI Foundry project endpoint URI.</param>
    /// <param name="prompt">The full prompt to send (caller combines system + user text as needed).</param>
    /// <param name="deploymentName">Model deployment name used for MCP continuation options.</param>
    /// <param name="cancellationToken"></param>
    /// <returns>The agent's text response.</returns>
    Task<string> AnalyzeAsync(
        string agentName,
        Uri projectEndpoint,
        string prompt,
        string? deploymentName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Send a chat message to the Azure AI Foundry agent and return the answer with its response id.
    /// A new conversation starts with the chat instructions; pass the previous response id to continue one.
    /// </summary>
    /// <param name="agentName">Name of the Foundry agent to invoke.</param>
    /// <param name="projectEndpoint">Azure AI Foundry project endpoint URI.</param>
    /// <param name="prompt">The user's message.</param>
    /// <param name="previousResponseId">The response id of the previous answer, to ask a follow-up question.</param>
    /// <param name="deploymentName">Model deployment name used for MCP continuation options.</param>
    /// <param name="cancellationToken"></param>
    /// <returns>The agent's answer and its response id.</returns>
    Task<AIAgentChatResponseModel> ChatAsync(
        string agentName,
        Uri projectEndpoint,
        string prompt,
        string? previousResponseId = null,
        string? deploymentName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Send a chat message to the configured chat agent and return the answer with its response id.
    /// When a local agent URL is configured (Azure:AI:LocalAgent:Url) the local agent answers;
    /// otherwise the default Azure AI Foundry agent does.
    /// A new conversation starts with the chat instructions; pass the previous response id to continue one.
    /// </summary>
    /// <param name="prompt">The user's message.</param>
    /// <param name="previousResponseId">The response id of the previous answer, to ask a follow-up question.</param>
    /// <param name="cancellationToken"></param>
    /// <returns>The agent's answer and its response id.</returns>
    /// <exception cref="InvalidOperationException">The agent is not configured, or it could not answer.</exception>
    Task<AIAgentChatResponseModel> ChatAsync(
        string prompt,
        string? previousResponseId = null,
        CancellationToken cancellationToken = default);
}
