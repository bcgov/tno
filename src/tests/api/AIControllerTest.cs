using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.AspNetCore.Mvc;
using Moq;
using TNO.AI;
using TNO.AI.Models;
using TNO.API.Areas.Subscriber.Controllers;
using TNO.API.Areas.Subscriber.Models.AI;
using TNO.API.Models;
using TNO.TemplateEngine;
using Xunit;

namespace TNO.Test.API;

/// <summary>
/// The subscriber AI chat leaves the choice of agent to the service and turns its failures into a 400.
/// </summary>
public class AIControllerTest
{
    private readonly Mock<IAIAgentService> _agent = new();

    private AIController Controller() => new(_agent.Object);

    private static string? ErrorOf(IActionResult result)
    {
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        return Assert.IsType<ErrorResponseModel>(badRequest.Value).Error;
    }

    [Fact]
    public async Task AnswerCarriesTheResponseId()
    {
        _agent.Setup(a => a.ChatAsync("Hello?", "ses_abc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AIAgentChatResponseModel { Text = "<p>Hi</p>", ResponseId = "ses_abc" });

        var result = await Controller().Analyze(new AIRequestModel { Prompt = "Hello?", PreviousResponseId = "ses_abc" }, TestContext.Current.CancellationToken);

        var json = Assert.IsType<JsonResult>(result);
        var model = Assert.IsType<AIResponseModel>(json.Value);
        Assert.Equal("<p>Hi</p>", model.Text);
        Assert.Equal("ses_abc", model.ResponseId);
    }

    [Fact]
    public async Task EmptyPreviousResponseIdStartsANewConversation()
    {
        _agent.Setup(a => a.ChatAsync("Hello?", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AIAgentChatResponseModel { Text = "<p>Hi</p>", ResponseId = "ses_new" });

        var result = await Controller().Analyze(new AIRequestModel { Prompt = "Hello?", PreviousResponseId = " " }, TestContext.Current.CancellationToken);

        Assert.IsType<JsonResult>(result);
        _agent.Verify(a => a.ChatAsync("Hello?", null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("Azure AI project endpoint is not configured.")]
    [InlineData("Azure AI default agent name is not configured.")]
    [InlineData(AIAgentMessages.ConversationExpired)]
    [InlineData("The local AI agent rejected the password.")]
    public async Task ServiceFailureIsABadRequestWithItsMessage(string message)
    {
        _agent.Setup(a => a.ChatAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(message));

        var result = await Controller().Analyze(new AIRequestModel { Prompt = "Hello?" }, TestContext.Current.CancellationToken);

        Assert.Equal(message, ErrorOf(result));
    }

    [Fact]
    public async Task ExpiredFoundryResponseIsReportedAsExpired()
    {
        _agent.Setup(a => a.ChatAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ClientResultException("Not found", new StubResponse(404)));

        var result = await Controller().Analyze(new AIRequestModel { Prompt = "Hello?", PreviousResponseId = "resp_old" }, TestContext.Current.CancellationToken);

        Assert.Equal(AIAgentMessages.ConversationExpired, ErrorOf(result));
    }

    [Fact]
    public async Task InvalidPreviousResponseIdIsRejectedBeforeTheService()
    {
        var result = await Controller().Analyze(new AIRequestModel { Prompt = "Hello?", PreviousResponseId = "../ses" }, TestContext.Current.CancellationToken);

        Assert.Equal("The previous response id is invalid.", ErrorOf(result));
        _agent.VerifyNoOtherCalls();
    }

    /// <summary>
    /// A pipeline response with only a status, for a ClientResultException.
    /// </summary>
    private class StubResponse : PipelineResponse
    {
        private readonly int _status;

        public StubResponse(int status)
        {
            _status = status;
        }

        public override int Status => _status;
        public override string ReasonPhrase => "";
        public override Stream? ContentStream { get; set; }
        public override BinaryData Content => BinaryData.Empty;
        public override BinaryData BufferContent(CancellationToken cancellationToken = default) => BinaryData.Empty;
        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(BinaryData.Empty);
        public override void Dispose() { }
        protected override PipelineResponseHeaders HeadersCore => throw new NotSupportedException();
    }
}
