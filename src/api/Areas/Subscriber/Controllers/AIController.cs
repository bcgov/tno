using TNO.API.Filters;
using System.ClientModel;
using System.Net;
using System.Net.Mime;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using TNO.AI;
using TNO.API.Areas.Subscriber.Models.AI;
using TNO.API.Models;
using TNO.Keycloak;
using TNO.TemplateEngine;

namespace TNO.API.Areas.Subscriber.Controllers;

/// <summary>
/// AIController class, provides AI analysis endpoints for the subscriber area.
/// </summary>
[ClientRoleAuthorize(ClientRole.Administrator)]
[SubscriberFeature("aiAnalysis")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ApiController]
[Area("subscriber")]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[area]/ai")]
[Route("api/[area]/ai")]
[Route("v{version:apiVersion}/[area]/ai")]
[Route("[area]/ai")]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Unauthorized)]
[ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.Forbidden)]
public partial class AIController : ControllerBase
{
    #region Variables
    private readonly IAIAgentService _aiAgent;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a AIController object, initializes with specified parameters.
    /// </summary>
    /// <param name="aiAgent"></param>
    public AIController(IAIAgentService aiAgent)
    {
        _aiAgent = aiAgent;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// Send a prompt to the configured chat agent (the local AI agent when one is configured, otherwise the Azure AI Foundry agent) and return its answer.
    /// The answer includes a response id; send it back as the previous response id to ask a follow-up question.
    /// </summary>
    /// <param name="model"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    [HttpPost("analyze")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(AIResponseModel), (int)HttpStatusCode.OK)]
    [ProducesResponseType(typeof(ErrorResponseModel), (int)HttpStatusCode.BadRequest)]
    [SwaggerOperation(Tags = new[] { "AI" })]
    public async Task<IActionResult> Analyze(
        [FromBody] AIRequestModel model,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(model.Prompt))
            return BadRequest(new ErrorResponseModel("Prompt is required.", ""));

        if (!string.IsNullOrWhiteSpace(model.PreviousResponseId) && !ResponseIdPattern().IsMatch(model.PreviousResponseId))
            return BadRequest(new ErrorResponseModel("The previous response id is invalid.", ""));

        try
        {
            var result = await _aiAgent.ChatAsync(
                prompt: model.Prompt,
                previousResponseId: string.IsNullOrWhiteSpace(model.PreviousResponseId) ? null : model.PreviousResponseId,
                cancellationToken: cancellationToken);

            return new JsonResult(new AIResponseModel { Text = result.Text, ResponseId = result.ResponseId });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ErrorResponseModel(ex.Message, ""));
        }
        catch (ClientResultException ex) when (!string.IsNullOrWhiteSpace(model.PreviousResponseId) &&
            ex.Status is (int)HttpStatusCode.NotFound or (int)HttpStatusCode.BadRequest)
        {
            return BadRequest(new ErrorResponseModel(AIAgentMessages.ConversationExpired, ""));
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,256}$")]
    private static partial Regex ResponseIdPattern();
    #endregion
}
