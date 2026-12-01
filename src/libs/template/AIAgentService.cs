using TNO.AI;
using TNO.AI.Models;
using TNO.AI.Prompts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.TemplateEngine.Config;

namespace TNO.TemplateEngine;

/// <summary>
/// AIAgentService class, sends prompts to the configured Azure AI Foundry agent.
/// </summary>
public class AIAgentService : IAIAgentService
{
    #region Variables
    private readonly AzureAIOptions? _options;
    private readonly ILogger<AIAgentService> _logger;
    private readonly IAIAgentClient _client;
    private readonly ILocalAgentClient _localClient;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of an AIAgentService object.
    /// </summary>
    public AIAgentService(IOptions<AzureOptions> azureOptions, IAIAgentClient client, ILocalAgentClient localClient, ILogger<AIAgentService> logger)
    {
        _options = azureOptions.Value.AI;
        _client = client;
        _localClient = localClient;
        _logger = logger;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Send a prompt to the Azure AI Foundry agent and return the text response.
    /// Credentials are read from configuration; agentName and projectEndpoint are supplied per-call.
    /// Automatically approves MCP tool calls as Azure Foundry requires explicit approval.
    /// </summary>
    public async Task<string> AnalyzeAsync(
        string agentName,
        Uri projectEndpoint,
        string prompt,
        string? deploymentName = null,
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Sending request to Foundry agent '{AgentName}'", agentName);

        var request = new AIAgentRequestModel
        {
            AgentName = agentName,
            ProjectEndpoint = projectEndpoint,
            Prompt = prompt,
            DeploymentName = deploymentName,
            TenantId = _options?.TenantId,
            ClientId = _options?.ClientId,
            ClientSecret = _options?.ClientSecret,
        };

        return await _client.AnalyzeAsync(request, cancellationToken);
    }

    /// <summary>
    /// Send a chat message to the Azure AI Foundry agent and return the answer with its response id.
    /// A new conversation starts with the chat instructions; pass the previous response id to continue one.
    /// </summary>
    public async Task<AIAgentChatResponseModel> ChatAsync(
        string agentName,
        Uri projectEndpoint,
        string prompt,
        string? previousResponseId = null,
        string? deploymentName = null,
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Sending chat message to Foundry agent '{AgentName}'", agentName);

        var request = new AIAgentChatRequestModel
        {
            AgentName = agentName,
            ProjectEndpoint = projectEndpoint,
            Prompt = prompt,
            PreviousResponseId = previousResponseId,
            Instructions = AIChatInstructions.Build(_options?.ChatInstructions),
            DeploymentName = deploymentName,
            TenantId = _options?.TenantId,
            ClientId = _options?.ClientId,
            ClientSecret = _options?.ClientSecret,
        };

        return await _client.ChatAsync(request, cancellationToken);
    }

    /// <summary>
    /// Send a chat message to the configured chat agent and return the answer with its response id.
    /// When a local agent URL is configured (Azure:AI:LocalAgent:Url) the local agent answers;
    /// otherwise the default Azure AI Foundry agent does.
    /// A new conversation starts with the chat instructions; pass the previous response id to continue one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The agent is not configured, or it could not answer.</exception>
    public async Task<AIAgentChatResponseModel> ChatAsync(
        string prompt,
        string? previousResponseId = null,
        CancellationToken cancellationToken = default)
    {
        var localAgent = _options?.LocalAgent;
        if (!string.IsNullOrWhiteSpace(localAgent?.Url))
        {
            if (!Uri.TryCreate(localAgent.Url, UriKind.Absolute, out var url))
                throw new InvalidOperationException("The local AI agent URL is invalid.");

            _logger.LogDebug("Sending chat message to the local AI agent at '{Url}'", url);
            var request = new LocalAgentChatRequestModel
            {
                Url = url,
                Password = localAgent.Password,
                AgentName = localAgent.AgentName,
                Timeout = TimeSpan.FromSeconds(localAgent.TimeoutSeconds > 0 ? localAgent.TimeoutSeconds : new LocalAgentOptions().TimeoutSeconds),
                Prompt = prompt,
                Instructions = AIChatInstructions.Build(_options?.ChatInstructions),
                SessionId = previousResponseId,
            };
            return await _localClient.ChatAsync(request, cancellationToken);
        }

        if (_options?.ProjectEndpoint == null)
            throw new InvalidOperationException("Azure AI project endpoint is not configured.");

        if (string.IsNullOrWhiteSpace(_options.DefaultAgentName))
            throw new InvalidOperationException("Azure AI default agent name is not configured.");

        return await ChatAsync(
            agentName: _options.DefaultAgentName,
            projectEndpoint: _options.ProjectEndpoint,
            prompt: prompt,
            previousResponseId: previousResponseId,
            deploymentName: _options.DefaultModelDeploymentName,
            cancellationToken: cancellationToken);
    }
    #endregion
}
