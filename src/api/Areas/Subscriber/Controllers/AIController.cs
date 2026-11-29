using System.ClientModel;
using System.Net;
using System.Net.Mime;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;
using TNO.API.Areas.Subscriber.Models.AI;
using TNO.API.Models;
using TNO.Keycloak;
using TNO.TemplateEngine;
using TNO.TemplateEngine.Config;

namespace TNO.API.Areas.Subscriber.Controllers;

/// <summary>
/// AIController class, provides AI analysis endpoints for the subscriber area.
/// </summary>
[ClientRoleAuthorize(ClientRole.Administrator)]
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
    private readonly AzureAIOptions? _azureAI;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a AIController object, initializes with specified parameters.
    /// </summary>
    /// <param name="aiAgent"></param>
    /// <param name="azureOptions"></param>
    public AIController(IAIAgentService aiAgent, IOptions<AzureOptions> azureOptions)
    {
        _aiAgent = aiAgent;
        _azureAI = azureOptions.Value.AI;
    }
    #endregion

    #region Endpoints
    /// <summary>
    /// Send a prompt to the configured Azure AI Foundry agent and return its answer.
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

        if (_azureAI?.ProjectEndpoint == null)
            return BadRequest(new ErrorResponseModel("Azure AI project endpoint is not configured.", ""));

        if (string.IsNullOrWhiteSpace(_azureAI.DefaultAgentName))
            return BadRequest(new ErrorResponseModel("Azure AI default agent name is not configured.", ""));

        try
        {
            var result = await _aiAgent.ChatAsync(
                agentName: _azureAI.DefaultAgentName,
                projectEndpoint: _azureAI.ProjectEndpoint,
                prompt: model.Prompt,
                previousResponseId: string.IsNullOrWhiteSpace(model.PreviousResponseId) ? null : model.PreviousResponseId,
                deploymentName: _azureAI.DefaultModelDeploymentName,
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
            return BadRequest(new ErrorResponseModel("This conversation can no longer be continued. Start a new conversation.", ""));
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,256}$")]
    private static partial Regex ResponseIdPattern();
    #endregion
}
