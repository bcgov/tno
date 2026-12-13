using System.Net;
using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TNO.AI;
using TNO.AI.Models;

namespace TNO.Test.AI;

/// <summary>
/// Tests for how the opencode client drives a local agent's HTTP API.
/// </summary>
public class OpenCodeAgentClientTest
{
    #region Helpers
    private const string SessionId = "ses_abc123";
    private const string UserMessageId = "msg_user1";

    /// <summary>
    /// A request the stub received.
    /// </summary>
    private record Call(string Method, string Path, string? Body, string? Authorization);

    /// <summary>
    /// Answers each request with the first matching route; a route with several responses uses them in turn
    /// and repeats the last one.
    /// </summary>
    private class StubHandler : HttpMessageHandler
    {
        private readonly List<(string Method, string Path, Queue<Func<CancellationToken, Task<HttpResponseMessage>>> Responses)> _routes = new();

        public List<Call> Calls { get; } = new();

        public StubHandler On(string method, string path, params Func<CancellationToken, Task<HttpResponseMessage>>[] responses)
        {
            _routes.Add((method, path, new Queue<Func<CancellationToken, Task<HttpResponseMessage>>>(responses)));
            return this;
        }

        public StubHandler On(string method, string path, params (HttpStatusCode Status, string? Body)[] responses)
        {
            return On(method, path, responses.Select(r => (Func<CancellationToken, Task<HttpResponseMessage>>)(_ => Task.FromResult(Respond(r.Status, r.Body)))).ToArray());
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            this.Calls.Add(new Call(request.Method.Method, path, body, request.Headers.Authorization?.ToString()));

            var route = _routes.FirstOrDefault(r => r.Method == request.Method.Method && r.Path == path);
            if (route.Responses == null) return Respond(HttpStatusCode.NotImplemented, $"{{\"message\":\"no route for {request.Method} {path}\"}}");
            var respond = route.Responses.Count > 1 ? route.Responses.Dequeue() : route.Responses.Peek();
            return await respond(cancellationToken);
        }
    }

    private class StubFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public string? Name { get; private set; }

        public StubFactory(HttpMessageHandler handler)
        {
            _handler = handler;
        }

        public HttpClient CreateClient(string name)
        {
            this.Name = name;
            return new HttpClient(_handler, false) { Timeout = Timeout.InfiniteTimeSpan };
        }
    }

    private static HttpResponseMessage Respond(HttpStatusCode status, string? body)
    {
        var response = new HttpResponseMessage(status);
        if (body != null) response.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return response;
    }

    private static OpenCodeAgentClient Client(StubHandler handler)
    {
        return new OpenCodeAgentClient(new StubFactory(handler), NullLogger<OpenCodeAgentClient>.Instance)
        {
            McpRetryDelay = TimeSpan.Zero,
            WaitRetryDelay = TimeSpan.Zero,
        };
    }

    private static LocalAgentChatRequestModel Request(string? sessionId = null, TimeSpan? timeout = null)
    {
        return new LocalAgentChatRequestModel
        {
            Url = new Uri("http://agent:4096"),
            Password = "secret",
            AgentName = "mmi-search",
            Timeout = timeout ?? TimeSpan.FromSeconds(30),
            Prompt = "What is in the news?",
            Instructions = "Answer in HTML.",
            SessionId = sessionId,
        };
    }

    private const string McpConnected = "{\"location\":{\"directory\":\"/\"},\"data\":[{\"name\":\"elastic\",\"status\":{\"status\":\"connected\"}}]}";
    private const string McpEmpty = "{\"location\":{\"directory\":\"/\"},\"data\":[]}";
    private const string McpFailed = "{\"location\":{\"directory\":\"/\"},\"data\":[{\"name\":\"elastic\",\"status\":{\"status\":\"failed\",\"error\":\"refused\"}}]}";
    private const string Session = "{\"data\":{\"id\":\"" + SessionId + "\",\"projectID\":\"p\",\"agent\":\"mmi-search\",\"cost\":0,\"tokens\":{\"input\":0,\"output\":0,\"reasoning\":0,\"cache\":{\"read\":0,\"write\":0}},\"time\":{\"created\":1,\"updated\":1},\"title\":\"MMI AI chat\",\"location\":{\"directory\":\"/\"}}}";
    private const string Prompted = "{\"data\":{\"id\":\"" + UserMessageId + "\",\"sessionID\":\"" + SessionId + "\",\"time\":{\"created\":2},\"type\":\"user\",\"payload\":{\"text\":\"What is in the news?\"},\"delivery\":\"queue\"}}";
    private const string NotFound = "{\"_tag\":\"SessionNotFoundError\",\"sessionID\":\"" + SessionId + "\",\"message\":\"Session not found\"}";

    private static string Messages(params string[] newestFirst)
    {
        return "{\"data\":[" + string.Join(",", newestFirst) + "],\"cursor\":{\"previous\":null,\"next\":null}}";
    }

    private static string User(string id = UserMessageId) => "{\"id\":\"" + id + "\",\"type\":\"user\",\"text\":\"q\",\"time\":{\"created\":2}}";
    private static string Assistant(string id, params string[] texts) =>
        "{\"id\":\"" + id + "\",\"type\":\"assistant\",\"agent\":\"mmi-search\",\"model\":{\"id\":\"m\",\"providerID\":\"foundry\"},\"time\":{\"created\":3},\"content\":["
        + string.Join(",", texts.Select(t => "{\"type\":\"text\",\"text\":\"" + t + "\"}").Prepend("{\"type\":\"tool\",\"tool\":\"elastic_search\"}"))
        + "]}";
    private static string Idle(string id, string outcome, string? error = null) =>
        "{\"id\":\"" + id + "\",\"type\":\"idle\",\"outcome\":\"" + outcome + "\",\"time\":{\"created\":4}"
        + (error == null ? "" : ",\"error\":{\"type\":\"provider\",\"message\":\"" + error + "\"}") + "}";

    private const string McpPath = "/api/mcp";
    private const string ConnectPath = "/api/experimental/mcp/elastic/connect";
    private const string SessionPath = "/api/session";
    private const string InstructionsPath = "/api/experimental/session/" + SessionId + "/instructions/entries/mmi-chat";
    private const string PromptPath = "/api/session/" + SessionId + "/prompt";
    private const string WaitPath = "/api/experimental/session/" + SessionId + "/wait";
    private const string MessagesPath = "/api/session/" + SessionId + "/message?order=desc&limit=50";
    private const string InterruptPath = "/api/session/" + SessionId + "/interrupt";
    private const string DeletePath = "/api/session/" + SessionId;

    private static StubHandler NewConversation(string messages)
    {
        return new StubHandler()
            .On("GET", McpPath, (HttpStatusCode.OK, McpConnected))
            .On("POST", SessionPath, (HttpStatusCode.OK, Session))
            .On("PUT", InstructionsPath, (HttpStatusCode.NoContent, null))
            .On("POST", PromptPath, (HttpStatusCode.OK, Prompted))
            .On("POST", WaitPath, (HttpStatusCode.NoContent, null))
            .On("GET", MessagesPath, (HttpStatusCode.OK, messages))
            .On("POST", InterruptPath, (HttpStatusCode.OK, "{}"))
            .On("DELETE", DeletePath, (HttpStatusCode.NoContent, null));
    }

    private static StubHandler FollowUp(params (HttpStatusCode Status, string? Body)[] messages)
    {
        return new StubHandler()
            .On("POST", PromptPath, (HttpStatusCode.OK, Prompted))
            .On("POST", WaitPath, (HttpStatusCode.NoContent, null))
            .On("GET", MessagesPath, messages)
            .On("POST", InterruptPath, (HttpStatusCode.OK, "{}"))
            .On("DELETE", DeletePath, (HttpStatusCode.NoContent, null));
    }

    private static string[] Paths(StubHandler handler) => handler.Calls.Select(c => $"{c.Method} {c.Path}").ToArray();
    #endregion

    [Fact]
    public async Task NewConversationCreatesSessionSendsInstructionsOnceAndReturnsAnswer()
    {
        var handler = NewConversation(Messages(Idle("msg_idle", "succeeded"), Assistant("msg_a2", "<p>Answer</p>", "<p>More</p>"), Assistant("msg_a1", "thinking"), User()));
        var factory = new StubFactory(handler);
        var client = new OpenCodeAgentClient(factory, NullLogger<OpenCodeAgentClient>.Instance);

        var result = await client.ChatAsync(Request(), TestContext.Current.CancellationToken);

        result.Text.Should().Be("<p>Answer</p>\n<p>More</p>");
        result.ResponseId.Should().Be(SessionId);
        factory.Name.Should().Be(OpenCodeAgentClient.HttpClientName);
        Paths(handler).Should().Equal(
            $"GET {McpPath}",
            $"POST {SessionPath}",
            $"PUT {InstructionsPath}",
            $"POST {PromptPath}",
            $"POST {WaitPath}",
            $"GET {MessagesPath}");
        handler.Calls.Should().OnlyContain(c => c.Authorization == "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("opencode:secret")));
        handler.Calls[1].Body.Should().Be("{\"title\":\"MMI AI chat\",\"agent\":\"mmi-search\"}");
        handler.Calls[2].Body.Should().Be("{\"value\":\"Answer in HTML.\"}");
        handler.Calls[3].Body.Should().Be("{\"text\":\"What is in the news?\"}");
    }

    [Fact]
    public async Task FollowUpUsesTheSessionWithoutCreatingOneOrSendingInstructions()
    {
        var handler = FollowUp((HttpStatusCode.OK, Messages(Idle("msg_idle2", "succeeded"), Assistant("msg_a2", "<p>Follow-up</p>"), User(), Idle("msg_idle1", "succeeded"), Assistant("msg_a1", "<p>First</p>"))));

        var result = await Client(handler).ChatAsync(Request(SessionId), TestContext.Current.CancellationToken);

        result.Text.Should().Be("<p>Follow-up</p>");
        result.ResponseId.Should().Be(SessionId);
        Paths(handler).Should().Equal($"POST {PromptPath}", $"POST {WaitPath}", $"GET {MessagesPath}");
    }

    [Fact]
    public async Task StaleSessionIsReportedAsExpired()
    {
        var handler = new StubHandler().On("POST", PromptPath, (HttpStatusCode.NotFound, NotFound));

        var act = () => Client(handler).ChatAsync(Request(SessionId), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage(AIAgentMessages.ConversationExpired);
        Paths(handler).Should().Equal($"POST {PromptPath}");
    }

    [Fact]
    public async Task RejectedSessionIdIsReportedAsExpired()
    {
        var handler = new StubHandler().On("POST", "/api/session/resp_foundry1/prompt",
            (HttpStatusCode.BadRequest, "{\"_tag\":\"InvalidRequestError\",\"message\":\"Expected a string matching the pattern ^ses\"}"));

        var act = () => Client(handler).ChatAsync(Request("resp_foundry1"), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage(AIAgentMessages.ConversationExpired);
    }

    [Fact]
    public async Task FailedOutcomeReportsTheAgentError()
    {
        var handler = FollowUp((HttpStatusCode.OK, Messages(Idle("msg_idle", "failed", "Rate limit reached"), Assistant("msg_a"), User())));

        var act = () => Client(handler).ChatAsync(Request(SessionId), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The AI agent failed: Rate limit reached");
        Paths(handler).Should().NotContain($"DELETE {DeletePath}");
    }

    [Fact]
    public async Task SucceededWithoutTextReportsNoAnswer()
    {
        var handler = FollowUp((HttpStatusCode.OK, Messages(Idle("msg_idle", "succeeded"), Assistant("msg_a"), User())));

        var act = () => Client(handler).ChatAsync(Request(SessionId), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The AI agent returned no answer.");
    }

    [Fact]
    public async Task EarlyWaitWaitsAgainUntilTheTurnIsIdle()
    {
        var handler = FollowUp(
            (HttpStatusCode.OK, Messages(Assistant("msg_a2", "partial"), User(), Idle("msg_idle1", "succeeded"), Assistant("msg_a1", "<p>Old</p>"))),
            (HttpStatusCode.OK, Messages(Idle("msg_idle2", "succeeded"), Assistant("msg_a2", "<p>New</p>"), User(), Idle("msg_idle1", "succeeded"), Assistant("msg_a1", "<p>Old</p>"))));

        var result = await Client(handler).ChatAsync(Request(SessionId), TestContext.Current.CancellationToken);

        result.Text.Should().Be("<p>New</p>");
        Paths(handler).Should().Equal(
            $"POST {PromptPath}",
            $"POST {WaitPath}",
            $"GET {MessagesPath}",
            $"POST {WaitPath}",
            $"GET {MessagesPath}");
    }

    [Fact]
    public async Task UnrecordedUserMessageIsNotMistakenForAnEarlierTurn()
    {
        var handler = FollowUp(
            (HttpStatusCode.OK, Messages(Idle("msg_idle1", "succeeded"), Assistant("msg_a1", "<p>Old</p>"), User("msg_user0"))),
            (HttpStatusCode.OK, Messages(Idle("msg_idle2", "succeeded"), Assistant("msg_a2", "<p>New</p>"), User(), Idle("msg_idle1", "succeeded"), Assistant("msg_a1", "<p>Old</p>"), User("msg_user0"))));

        var result = await Client(handler).ChatAsync(Request(SessionId), TestContext.Current.CancellationToken);

        result.Text.Should().Be("<p>New</p>");
    }

    [Fact]
    public async Task DeadlineInterruptsTheSessionAndReportsTheTimeout()
    {
        var handler = new StubHandler()
            .On("POST", PromptPath, (HttpStatusCode.OK, Prompted))
            .On("POST", WaitPath, async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Respond(HttpStatusCode.NoContent, null);
            })
            .On("POST", InterruptPath, (HttpStatusCode.OK, "{}"));

        var request = Request(SessionId, TimeSpan.FromMilliseconds(200));
        var act = () => Client(handler).ChatAsync(request, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The AI agent did not answer within 1 seconds.");
        Paths(handler).Should().Equal($"POST {PromptPath}", $"POST {WaitPath}", $"POST {InterruptPath}");
    }

    [Fact]
    public async Task CallerCancellationInterruptsTheSessionAndRethrows()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var handler = new StubHandler()
            .On("POST", PromptPath, (HttpStatusCode.OK, Prompted))
            .On("POST", WaitPath, async token =>
            {
                cancel.Cancel();
                await Task.Delay(Timeout.Infinite, token);
                return Respond(HttpStatusCode.NoContent, null);
            })
            .On("POST", InterruptPath, (HttpStatusCode.OK, "{}"));

        var act = () => Client(handler).ChatAsync(Request(SessionId), cancel.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        Paths(handler).Should().Equal($"POST {PromptPath}", $"POST {WaitPath}", $"POST {InterruptPath}");
    }

    [Fact]
    public async Task FirstTurnFailureDeletesTheSession()
    {
        var handler = NewConversation(Messages(Idle("msg_idle", "failed", "Model not found"), User()));

        var act = () => Client(handler).ChatAsync(Request(), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The AI agent failed: Model not found");
        Paths(handler).Last().Should().Be($"DELETE {DeletePath}");
    }

    [Fact]
    public async Task FirstTurnDeadlineInterruptsAndDeletesTheSession()
    {
        var handler = new StubHandler()
            .On("GET", McpPath, (HttpStatusCode.OK, McpConnected))
            .On("POST", SessionPath, (HttpStatusCode.OK, Session))
            .On("PUT", InstructionsPath, (HttpStatusCode.NoContent, null))
            .On("POST", PromptPath, (HttpStatusCode.OK, Prompted))
            .On("POST", WaitPath, async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Respond(HttpStatusCode.NoContent, null);
            })
            .On("POST", InterruptPath, (HttpStatusCode.OK, "{}"))
            .On("DELETE", DeletePath, (HttpStatusCode.NoContent, null));

        var act = () => Client(handler).ChatAsync(Request(timeout: TimeSpan.FromMilliseconds(200)), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The AI agent did not answer within 1 seconds.");
        Paths(handler).TakeLast(2).Should().Equal($"POST {InterruptPath}", $"DELETE {DeletePath}");
    }

    [Fact]
    public async Task McpNotConnectedRetriesConnectsOnceThenFails()
    {
        var handler = new StubHandler()
            .On("GET", McpPath, (HttpStatusCode.OK, McpEmpty), (HttpStatusCode.OK, McpFailed))
            .On("POST", ConnectPath, (HttpStatusCode.NoContent, null));

        var act = () => Client(handler).ChatAsync(Request(), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The local AI agent cannot reach its search tools.");
        Paths(handler).Should().Equal(
            $"GET {McpPath}", $"GET {McpPath}", $"GET {McpPath}", $"GET {McpPath}", $"GET {McpPath}",
            $"POST {ConnectPath}",
            $"GET {McpPath}");
    }

    [Fact]
    public async Task McpConnectedOnRetryStartsTheConversation()
    {
        var handler = new StubHandler()
            .On("GET", McpPath, (HttpStatusCode.OK, McpEmpty), (HttpStatusCode.OK, McpConnected))
            .On("POST", SessionPath, (HttpStatusCode.OK, Session))
            .On("PUT", InstructionsPath, (HttpStatusCode.NoContent, null))
            .On("POST", PromptPath, (HttpStatusCode.OK, Prompted))
            .On("POST", WaitPath, (HttpStatusCode.NoContent, null))
            .On("GET", MessagesPath, (HttpStatusCode.OK, Messages(Idle("msg_idle", "succeeded"), Assistant("msg_a", "<p>Answer</p>"), User())));

        var result = await Client(handler).ChatAsync(Request(), TestContext.Current.CancellationToken);

        result.Text.Should().Be("<p>Answer</p>");
        Paths(handler).Take(3).Should().Equal($"GET {McpPath}", $"GET {McpPath}", $"POST {SessionPath}");
        Paths(handler).Should().NotContain($"POST {ConnectPath}");
    }

    [Fact]
    public async Task RejectedPasswordIsReported()
    {
        var handler = new StubHandler().On("GET", McpPath, (HttpStatusCode.Unauthorized, "{\"_tag\":\"UnauthorizedError\",\"message\":\"Unauthorized\"}"));

        var act = () => Client(handler).ChatAsync(Request(), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The local AI agent rejected the password.");
    }

    [Fact]
    public async Task UnreachableAgentIsReported()
    {
        var handler = new StubHandler().On("GET", McpPath, _ => Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection refused")));

        var act = () => Client(handler).ChatAsync(Request(), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("The local AI agent is not reachable at http://agent:4096/.");
    }
}
