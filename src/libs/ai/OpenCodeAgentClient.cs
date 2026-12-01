using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TNO.AI.Models;

namespace TNO.AI;

/// <summary>
/// OpenCodeAgentClient class, chats with a local opencode agent (v2.3.2) through its HTTP API.
/// A new conversation checks the agent can reach its search tools, creates a session and gives it the instructions.
/// Every message is sent as a prompt, waited for, and read back from the session's messages.
/// The session id is returned as the response id, so a follow-up question continues the same session.
/// </summary>
public class OpenCodeAgentClient : ILocalAgentClient
{
    #region Variables
    /// <summary>
    /// The name of the HttpClient this client creates through the IHttpClientFactory.
    /// Register it with an infinite timeout; each chat message has its own deadline.
    /// </summary>
    public const string HttpClientName = "OpenCodeAgent";

    /// <summary>
    /// The name of the MCP server that gives the agent its search tools.
    /// </summary>
    public const string McpServerName = "elastic";

    /// <summary>
    /// The title given to every new session. Sending a title stops opencode from asking the model for one.
    /// </summary>
    public const string SessionTitle = "MMI AI chat";

    /// <summary>
    /// The key of the instruction entry that holds the chat instructions.
    /// </summary>
    public const string InstructionsKey = "mmi-chat";

    /// <summary>
    /// The user name for Basic authentication.
    /// </summary>
    private const string UserName = "opencode";

    /// <summary>
    /// How many messages are read back after each turn, newest first.
    /// </summary>
    private const int MessagePageSize = 50;

    /// <summary>
    /// How long a best-effort cleanup request (interrupt, delete) may take.
    /// </summary>
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    private readonly IHttpClientFactory _clientFactory;
    private readonly ILogger<OpenCodeAgentClient> _logger;
    #endregion

    #region Properties
    /// <summary>
    /// get/set - How many times the MCP server status is read before asking opencode to connect it.
    /// The server list can be empty until the first use.
    /// </summary>
    public int McpStatusAttempts { get; set; } = 5;

    /// <summary>
    /// get/set - How long to pause between reads of the MCP server status.
    /// </summary>
    public TimeSpan McpRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// get/set - How long to pause before waiting again when the session went idle without finishing the turn.
    /// </summary>
    public TimeSpan WaitRetryDelay { get; set; } = TimeSpan.FromMilliseconds(250);
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of an OpenCodeAgentClient object, initializes with specified parameters.
    /// </summary>
    /// <param name="clientFactory"></param>
    /// <param name="logger"></param>
    public OpenCodeAgentClient(IHttpClientFactory clientFactory, ILogger<OpenCodeAgentClient> logger)
    {
        _clientFactory = clientFactory;
        _logger = logger;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Send a chat message to the local agent and return the answer with its session id.
    /// The whole message, including a new session's setup, runs under the request's timeout.
    /// When the timeout passes or the caller cancels, the session is interrupted.
    /// When the first message of a new session fails, the session is deleted.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<AIAgentChatResponseModel> ChatAsync(LocalAgentChatRequestModel request, CancellationToken cancellationToken = default)
    {
        if (request.Url == null) throw new ArgumentException("Url is required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Prompt)) throw new ArgumentException("Prompt is required.", nameof(request));

        var client = _clientFactory.CreateClient(HttpClientName);
        var baseUrl = request.Url.AbsoluteUri.EndsWith('/') ? request.Url : new Uri(request.Url.AbsoluteUri + "/");
        var context = new TurnContext(client, baseUrl, request);
        var isNewConversation = string.IsNullOrWhiteSpace(request.SessionId);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(request.Timeout);
        var token = deadline.Token;

        string? sessionId = isNewConversation ? null : request.SessionId;
        var prompted = false;
        try
        {
            if (isNewConversation)
            {
                await EnsureSearchToolsAsync(context, token);
                sessionId = await CreateSessionAsync(context, token);
                if (!string.IsNullOrWhiteSpace(request.Instructions))
                    await SetInstructionsAsync(context, sessionId, request.Instructions, token);
            }

            var userMessageId = await PromptAsync(context, sessionId!, !isNewConversation, token);
            prompted = true;
            var text = await WaitForAnswerAsync(context, sessionId!, userMessageId, !isNewConversation, token);

            return new AIAgentChatResponseModel
            {
                Text = text,
                ResponseId = sessionId!,
            };
        }
        catch (Exception ex)
        {
            var isCancelled = ex is OperationCanceledException && cancellationToken.IsCancellationRequested;
            var isTimedOut = ex is OperationCanceledException && !isCancelled && deadline.IsCancellationRequested;

            if ((isCancelled || isTimedOut) && prompted && sessionId != null)
                await InterruptAsync(context, sessionId);
            if (isNewConversation && sessionId != null)
                await DeleteSessionAsync(context, sessionId);

            if (isTimedOut)
                throw new InvalidOperationException($"The AI agent did not answer within {Math.Ceiling(request.Timeout.TotalSeconds)} seconds.", ex);
            throw;
        }
    }

    /// <summary>
    /// Make sure the agent's search tools are connected.
    /// Read the MCP server status a few times, then ask opencode to connect it once.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task EnsureSearchToolsAsync(TurnContext context, CancellationToken cancellationToken)
    {
        var attempts = Math.Max(1, this.McpStatusAttempts);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            if (await IsSearchConnectedAsync(context, cancellationToken)) return;
            if (attempt < attempts) await Task.Delay(this.McpRetryDelay, cancellationToken);
        }

        _logger.LogWarning("Local AI agent: MCP server '{Server}' is not connected, asking it to connect", McpServerName);
        using (var connect = await SendRawAsync(context, HttpMethod.Post, $"api/experimental/mcp/{McpServerName}/connect", null, cancellationToken))
        {
            if (!connect.IsSuccessStatusCode)
                _logger.LogWarning("Local AI agent: connecting MCP server '{Server}' returned HTTP {Status}", McpServerName, (int)connect.StatusCode);
        }

        if (!await IsSearchConnectedAsync(context, cancellationToken))
            throw new InvalidOperationException("The local AI agent cannot reach its search tools.");
    }

    /// <summary>
    /// Whether the MCP server that gives the agent its search tools is connected.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    private async Task<bool> IsSearchConnectedAsync(TurnContext context, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(context, HttpMethod.Get, "api/mcp", null, false, cancellationToken);
        var json = await ReadJsonAsync(response, cancellationToken);
        if (!TryGetArray(json, "data", out var servers)) return false;
        foreach (var server in servers.EnumerateArray())
        {
            if (GetString(server, "name") != McpServerName) continue;
            return server.TryGetProperty("status", out var status) && GetString(status, "status") == "connected";
        }
        return false;
    }

    /// <summary>
    /// Create a session for a new conversation and return its id.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task<string> CreateSessionAsync(TurnContext context, CancellationToken cancellationToken)
    {
        var body = new Dictionary<string, string> { ["title"] = SessionTitle };
        if (!string.IsNullOrWhiteSpace(context.Request.AgentName)) body["agent"] = context.Request.AgentName;

        using var response = await SendAsync(context, HttpMethod.Post, "api/session", body, false, cancellationToken);
        var json = await ReadJsonAsync(response, cancellationToken);
        var id = json.TryGetProperty("data", out var data) ? GetString(data, "id") : null;
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("The local AI agent did not return a session id.");
        _logger.LogDebug("Local AI agent: created session {SessionId}", id);
        return id;
    }

    /// <summary>
    /// Give a new session the chat instructions.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="sessionId"></param>
    /// <param name="instructions"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    private async Task SetInstructionsAsync(TurnContext context, string sessionId, string instructions, CancellationToken cancellationToken)
    {
        var path = $"api/experimental/session/{Uri.EscapeDataString(sessionId)}/instructions/entries/{InstructionsKey}";
        using var response = await SendAsync(context, HttpMethod.Put, path, new { value = instructions }, false, cancellationToken);
    }

    /// <summary>
    /// Send the user's message to the session and return the id of the user message.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="sessionId"></param>
    /// <param name="isFollowUp"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task<string> PromptAsync(TurnContext context, string sessionId, bool isFollowUp, CancellationToken cancellationToken)
    {
        var path = $"api/session/{Uri.EscapeDataString(sessionId)}/prompt";
        using var response = await SendAsync(context, HttpMethod.Post, path, new { text = context.Request.Prompt }, isFollowUp, cancellationToken);
        var json = await ReadJsonAsync(response, cancellationToken);
        var id = json.TryGetProperty("data", out var data) ? GetString(data, "id") : null;
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("The local AI agent did not accept the message.");
        return id;
    }

    /// <summary>
    /// Wait for the session to finish the turn that started with the user message, and return the answer.
    /// The wait can end before the turn does, so wait again until the turn has an outcome or the deadline passes.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="sessionId"></param>
    /// <param name="userMessageId"></param>
    /// <param name="isFollowUp"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task<string> WaitForAnswerAsync(TurnContext context, string sessionId, string userMessageId, bool isFollowUp, CancellationToken cancellationToken)
    {
        var id = Uri.EscapeDataString(sessionId);
        while (true)
        {
            using (await SendAsync(context, HttpMethod.Post, $"api/experimental/session/{id}/wait", null, isFollowUp, cancellationToken)) { }

            using var response = await SendAsync(context, HttpMethod.Get, $"api/session/{id}/message?order=desc&limit={MessagePageSize}", null, isFollowUp, cancellationToken);
            var json = await ReadJsonAsync(response, cancellationToken);
            var turn = ReadTurn(json, userMessageId);
            if (turn != null) return GetAnswer(sessionId, turn.Value);

            _logger.LogDebug("Local AI agent: session {SessionId} has not finished the turn, waiting again", sessionId);
            await Task.Delay(this.WaitRetryDelay, cancellationToken);
        }
    }

    /// <summary>
    /// Read the messages newest first back to the user message.
    /// Return the newest idle message and the newest assistant message after the user message,
    /// or null when no idle message is newer than the user message.
    /// </summary>
    /// <param name="json"></param>
    /// <param name="userMessageId"></param>
    /// <returns></returns>
    private static (JsonElement Idle, JsonElement? Assistant)? ReadTurn(JsonElement json, string userMessageId)
    {
        if (!TryGetArray(json, "data", out var messages)) return null;

        JsonElement? idle = null;
        JsonElement? assistant = null;
        var count = 0;
        var foundUserMessage = false;
        foreach (var message in messages.EnumerateArray())
        {
            count++;
            if (GetString(message, "id") == userMessageId)
            {
                foundUserMessage = true;
                break;
            }
            var type = GetString(message, "type");
            if (type == "idle" && idle == null) idle = message;
            else if (type == "assistant" && assistant == null) assistant = message;
        }

        // A short page without the user message holds the whole history, so the message has not been
        // recorded yet and any idle message belongs to an earlier turn.
        // A full page without it means every message on the page is newer than it.
        if (!foundUserMessage && count < MessagePageSize) return null;
        if (idle == null) return null;
        return (idle.Value, assistant);
    }

    /// <summary>
    /// Turn the outcome of a finished turn into the answer text, or throw the agent's error.
    /// </summary>
    /// <param name="sessionId"></param>
    /// <param name="turn"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private string GetAnswer(string sessionId, (JsonElement Idle, JsonElement? Assistant) turn)
    {
        var outcome = GetString(turn.Idle, "outcome");
        if (outcome == "failed")
        {
            var error = GetErrorMessage(turn.Idle)
                ?? (turn.Assistant.HasValue ? GetErrorMessage(turn.Assistant.Value) : null)
                ?? "unknown error";
            _logger.LogWarning("Local AI agent: session {SessionId} failed: {Error}", sessionId, error);
            throw new InvalidOperationException($"The AI agent failed: {error}");
        }
        if (outcome == "interrupted")
            throw new InvalidOperationException("The AI agent was interrupted before it answered.");

        var text = turn.Assistant.HasValue ? GetText(turn.Assistant.Value) : "";
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("The AI agent returned no answer.");
        return text;
    }

    /// <summary>
    /// Join the text parts of an assistant message.
    /// </summary>
    /// <param name="assistant"></param>
    /// <returns></returns>
    private static string GetText(JsonElement assistant)
    {
        if (!TryGetArray(assistant, "content", out var content)) return "";
        var parts = content.EnumerateArray()
            .Where(part => GetString(part, "type") == "text")
            .Select(part => GetString(part, "text"))
            .Where(text => !string.IsNullOrWhiteSpace(text));
        return string.Join("\n", parts).Trim();
    }

    /// <summary>
    /// Interrupt the session, best effort, with its own short deadline.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="sessionId"></param>
    /// <returns></returns>
    private async Task InterruptAsync(TurnContext context, string sessionId)
    {
        await CleanupAsync(context, HttpMethod.Post, $"api/session/{Uri.EscapeDataString(sessionId)}/interrupt", sessionId);
    }

    /// <summary>
    /// Delete the session, best effort, with its own short deadline.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="sessionId"></param>
    /// <returns></returns>
    private async Task DeleteSessionAsync(TurnContext context, string sessionId)
    {
        await CleanupAsync(context, HttpMethod.Delete, $"api/session/{Uri.EscapeDataString(sessionId)}", sessionId);
    }

    /// <summary>
    /// Send a best-effort cleanup request; failures are logged and ignored.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="method"></param>
    /// <param name="path"></param>
    /// <param name="sessionId"></param>
    /// <returns></returns>
    private async Task CleanupAsync(TurnContext context, HttpMethod method, string path, string sessionId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(CleanupTimeout);
            using var response = await SendRawAsync(context, method, path, null, timeout.Token);
            if (!response.IsSuccessStatusCode)
                _logger.LogWarning("Local AI agent: {Method} for session {SessionId} returned HTTP {Status}", method, sessionId, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Local AI agent: {Method} for session {SessionId} failed", method, sessionId);
        }
    }

    /// <summary>
    /// Send a request and throw an InvalidOperationException with a message for the user when it is not successful.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="method"></param>
    /// <param name="path"></param>
    /// <param name="body"></param>
    /// <param name="isFollowUp">Whether a 404 or 400 means the conversation can no longer be continued.</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task<HttpResponseMessage> SendAsync(TurnContext context, HttpMethod method, string path, object? body, bool isFollowUp, CancellationToken cancellationToken)
    {
        var response = await SendRawAsync(context, method, path, body, cancellationToken);
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            if (isFollowUp && response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                throw new InvalidOperationException(AIAgentMessages.ConversationExpired);

            var detail = await ReadErrorAsync(response, cancellationToken);
            _logger.LogWarning("Local AI agent: {Method} {Path} returned HTTP {Status}: {Detail}", method, path, (int)response.StatusCode, detail);
            throw new InvalidOperationException($"The local AI agent returned HTTP {(int)response.StatusCode}: {detail}");
        }
    }

    /// <summary>
    /// Send a request with the Basic credentials.
    /// Throw when the agent cannot be reached or rejects the password; return any other response as is.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="method"></param>
    /// <param name="path"></param>
    /// <param name="body"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private static async Task<HttpResponseMessage> SendRawAsync(TurnContext context, HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, new Uri(context.BaseUrl, path));
        if (!string.IsNullOrEmpty(context.Request.Password))
            message.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{UserName}:{context.Request.Password}")));
        if (body != null) message.Content = JsonContent.Create(body);

        HttpResponseMessage response;
        try
        {
            response = await context.Client.SendAsync(message, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"The local AI agent is not reachable at {context.Request.Url}.", ex);
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            throw new InvalidOperationException("The local AI agent rejected the password.");
        }
        return response;
    }

    /// <summary>
    /// Read the response body as JSON.
    /// </summary>
    /// <param name="response"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("The local AI agent returned a response that is not JSON.", ex);
        }
    }

    /// <summary>
    /// Read the error message from an unsuccessful response.
    /// </summary>
    /// <param name="response"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            using var document = JsonDocument.Parse(body);
            var message = GetString(document.RootElement, "message");
            if (!string.IsNullOrWhiteSpace(message)) return message;
        }
        catch (JsonException)
        {
        }
        if (string.IsNullOrWhiteSpace(body)) return response.ReasonPhrase ?? response.StatusCode.ToString();
        return body.Length > 500 ? body[..500] : body;
    }

    /// <summary>
    /// The message of a message's structured error, if it has one.
    /// </summary>
    /// <param name="message"></param>
    /// <returns></returns>
    private static string? GetErrorMessage(JsonElement message)
    {
        return message.TryGetProperty("error", out var error) ? GetString(error, "message") : null;
    }

    /// <summary>
    /// The value of a string property, or null.
    /// </summary>
    /// <param name="element"></param>
    /// <param name="name"></param>
    /// <returns></returns>
    private static string? GetString(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// Get an array property.
    /// </summary>
    /// <param name="element"></param>
    /// <param name="name"></param>
    /// <param name="array"></param>
    /// <returns></returns>
    private static bool TryGetArray(JsonElement element, string name, out JsonElement array)
    {
        array = default;
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
            return false;
        array = value;
        return true;
    }
    #endregion

    #region Types
    /// <summary>
    /// The client, base URL and request of one chat message.
    /// </summary>
    /// <param name="Client"></param>
    /// <param name="BaseUrl"></param>
    /// <param name="Request"></param>
    private sealed record TurnContext(HttpClient Client, Uri BaseUrl, LocalAgentChatRequestModel Request);
    #endregion
}
