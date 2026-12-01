using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TNO.AI;
using TNO.AI.Models;
using TNO.TemplateEngine;
using TNO.TemplateEngine.Config;

namespace TNO.Test.AI;

/// <summary>
/// Tests for how the AI agent service chooses between the local agent and the Foundry agent.
/// </summary>
public class AIAgentServiceChatTest
{
    #region Helpers
    private class FakeFoundryClient : IAIAgentClient
    {
        public List<AIAgentChatRequestModel> Chats { get; } = new();

        public Task<string> AnalyzeAsync(AIAgentRequestModel request, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<AIAgentChatResponseModel> ChatAsync(AIAgentChatRequestModel request, CancellationToken cancellationToken = default)
        {
            this.Chats.Add(request);
            return Task.FromResult(new AIAgentChatResponseModel { Text = "foundry", ResponseId = "resp_1" });
        }
    }

    private class FakeLocalClient : ILocalAgentClient
    {
        public List<LocalAgentChatRequestModel> Chats { get; } = new();

        public Task<AIAgentChatResponseModel> ChatAsync(LocalAgentChatRequestModel request, CancellationToken cancellationToken = default)
        {
            this.Chats.Add(request);
            return Task.FromResult(new AIAgentChatResponseModel { Text = "local", ResponseId = "ses_1" });
        }
    }

    private static (AIAgentService Service, FakeFoundryClient Foundry, FakeLocalClient Local) Service(AzureAIOptions? ai)
    {
        var foundry = new FakeFoundryClient();
        var local = new FakeLocalClient();
        var service = new AIAgentService(Options.Create(new AzureOptions { AI = ai }), foundry, local, NullLogger<AIAgentService>.Instance);
        return (service, foundry, local);
    }

    private static AzureAIOptions Foundry() => new()
    {
        ProjectEndpoint = new Uri("https://foundry.test/api/projects/mmi"),
        DefaultAgentName = "search",
        DefaultModelDeploymentName = "gpt",
        TenantId = "tenant",
        ClientId = "client",
        ClientSecret = "secret",
        ChatInstructions = "Custom instructions.",
    };
    #endregion

    [Fact]
    public async Task LocalAgentUrlRoutesToTheLocalAgent()
    {
        var ai = Foundry();
        ai.LocalAgent = new LocalAgentOptions { Url = "http://agent:4096", Password = "pw", AgentName = "mmi-search", TimeoutSeconds = 90 };
        var (service, foundry, local) = Service(ai);

        var result = await service.ChatAsync("Hello?", "ses_prev", TestContext.Current.CancellationToken);

        result.Text.Should().Be("local");
        foundry.Chats.Should().BeEmpty();
        var request = local.Chats.Should().ContainSingle().Subject;
        request.Url.Should().Be(new Uri("http://agent:4096"));
        request.Password.Should().Be("pw");
        request.AgentName.Should().Be("mmi-search");
        request.Timeout.Should().Be(TimeSpan.FromSeconds(90));
        request.Prompt.Should().Be("Hello?");
        request.SessionId.Should().Be("ses_prev");
        request.Instructions.Should().StartWith("Custom instructions.");
    }

    [Fact]
    public async Task LocalAgentDoesNotNeedFoundryConfiguration()
    {
        var (service, foundry, local) = Service(new AzureAIOptions { LocalAgent = new LocalAgentOptions { Url = "http://agent:4096" } });

        var result = await service.ChatAsync("Hello?", null, TestContext.Current.CancellationToken);

        result.ResponseId.Should().Be("ses_1");
        local.Chats.Should().ContainSingle().Which.Timeout.Should().Be(TimeSpan.FromSeconds(180));
        foundry.Chats.Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutLocalAgentUrlRoutesToFoundry()
    {
        var (service, foundry, local) = Service(Foundry());

        var result = await service.ChatAsync("Hello?", "resp_prev", TestContext.Current.CancellationToken);

        result.Text.Should().Be("foundry");
        local.Chats.Should().BeEmpty();
        var request = foundry.Chats.Should().ContainSingle().Subject;
        request.AgentName.Should().Be("search");
        request.ProjectEndpoint.Should().Be(new Uri("https://foundry.test/api/projects/mmi"));
        request.DeploymentName.Should().Be("gpt");
        request.PreviousResponseId.Should().Be("resp_prev");
        request.Prompt.Should().Be("Hello?");
        request.Instructions.Should().StartWith("Custom instructions.");
    }

    [Fact]
    public async Task WithoutLocalAgentUrlMissingEndpointKeepsTheMessage()
    {
        var ai = Foundry();
        ai.ProjectEndpoint = null!;
        ai.LocalAgent = new LocalAgentOptions { Url = " " };
        var (service, foundry, local) = Service(ai);

        var act = () => service.ChatAsync("Hello?", null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Azure AI project endpoint is not configured.");
        foundry.Chats.Should().BeEmpty();
        local.Chats.Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutAzureAIConfigurationMissingEndpointKeepsTheMessage()
    {
        var (service, _, _) = Service(null);

        var act = () => service.ChatAsync("Hello?", null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Azure AI project endpoint is not configured.");
    }

    [Fact]
    public async Task WithoutLocalAgentUrlMissingAgentNameKeepsTheMessage()
    {
        var ai = Foundry();
        ai.DefaultAgentName = "";
        var (service, foundry, _) = Service(ai);

        var act = () => service.ChatAsync("Hello?", null, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Azure AI default agent name is not configured.");
        foundry.Chats.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TemplateEngineRegistersTheLocalAgentClient(bool singleton)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Azure:AI:LocalAgent:Url"] = "http://agent:4096",
            ["Azure:AI:LocalAgent:TimeoutSeconds"] = "120",
        }).Build();
        var services = new ServiceCollection().AddLogging();
        if (singleton) services.AddTemplateEngineSingleton(config);
        else services.AddTemplateEngine(config);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAIAgentService>().Should().BeOfType<AIAgentService>();
        scope.ServiceProvider.GetRequiredService<ILocalAgentClient>().Should().BeOfType<OpenCodeAgentClient>();
        provider.GetRequiredService<IHttpClientFactory>().CreateClient(OpenCodeAgentClient.HttpClientName).Timeout.Should().Be(Timeout.InfiniteTimeSpan);
        provider.GetRequiredService<IOptions<AzureOptions>>().Value.AI!.LocalAgent.TimeoutSeconds.Should().Be(120);
    }
}
