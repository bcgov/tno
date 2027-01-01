using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using TNO.API.Areas.Admin.Controllers;
using TNO.API.Areas.Admin.Models.ChartTemplate;
using TNO.API.Helpers;
using TNO.API.Models;
using TNO.DAL.Services;
using TNO.Elastic;
using TNO.TemplateEngine.Charts;
using TNO.TemplateEngine.Models.Charts;
using Xunit;

namespace TNO.Test.API;

/// <summary>
/// The admin chart preview answers with the image, or says why there is none: the chart service
/// refused the settings, or the chart service gave no usable answer.
/// </summary>
public class ChartPreviewResponseTest
{
    #region Variables
    private const string Image = "data:image/png;base64,AAAA";
    private const string RefusedMessage = "The chart could not be drawn with these settings.";
    private const string UnavailableMessage = "The chart service is not available.";

    /// <summary>
    /// The options the API writes its responses with.
    /// </summary>
    private static readonly JsonSerializerOptions ResponseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Mock<IReportHelper> _helper = new();
    #endregion

    #region Helpers
    private ChartTemplateController CreateController()
    {
        return new ChartTemplateController(
            Mock.Of<IChartTemplateService>(),
            _helper.Object,
            Mock.Of<IFolderService>(),
            Mock.Of<IFilterService>(),
            Options.Create(new ElasticOptions()));
    }

    private void RenderThrows(ChartRenderException exception)
    {
        _helper.Setup(h => h.GenerateBase64ImageAsync(It.IsAny<ChartRequestModel>(), It.IsAny<bool>())).ThrowsAsync(exception);
    }

    private async Task<ObjectResult> PreviewAsync()
    {
        return Assert.IsAssignableFrom<ObjectResult>(await CreateController().GenerateBase64Async(new ChartPreviewRequestModel()));
    }

    private static string Body(ObjectResult result) => JsonSerializer.Serialize(result.Value, ResponseOptions);
    #endregion

    #region Tests
    [Fact]
    public async Task ChartThatIsDrawn_IsReturned()
    {
        _helper.Setup(h => h.GenerateBase64ImageAsync(It.IsAny<ChartRequestModel>(), true)).ReturnsAsync(Image);

        var result = Assert.IsType<OkObjectResult>(await CreateController().GenerateBase64Async(new ChartPreviewRequestModel()));

        Assert.Equal(Image, result.Value);
    }

    [Fact]
    public async Task SettingsTheChartServiceRefuses_Answer400_WithTheReasonGiven()
    {
        RenderThrows(new ChartRenderException(HttpStatusCode.BadRequest, detail: "width is over the limit"));

        var result = await PreviewAsync();

        Assert.Equal(400, result.StatusCode);
        Assert.Equal(
            """{"error":"The chart could not be drawn with these settings.","type":"ChartRenderException","details":"width is over the limit"}""",
            Body(result));
    }

    [Fact]
    public async Task SettingsTheChartServiceRefuses_WithoutAReason_Answer400_WithEmptyDetails()
    {
        RenderThrows(new ChartRenderException(HttpStatusCode.BadRequest));

        var result = await PreviewAsync();

        Assert.Equal(400, result.StatusCode);
        Assert.Equal(
            """{"error":"The chart could not be drawn with these settings.","type":"ChartRenderException","details":""}""",
            Body(result));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(null)]
    public async Task AnyOtherAnswerOfTheChartService_OrNone_Answers502(HttpStatusCode? status)
    {
        RenderThrows(new ChartRenderException(status, status == null ? new HttpRequestException("Connection refused") : null, "a reason that is not passed on"));

        var result = await PreviewAsync();

        Assert.Equal(502, result.StatusCode);
        Assert.Equal(
            """{"error":"The chart service is not available.","type":"ChartRenderException","details":""}""",
            Body(result));
    }

    [Fact]
    public async Task ErrorResponse_HoldsOnlyTheFixedMessageAndTheReason()
    {
        RenderThrows(new ChartRenderException(HttpStatusCode.BadRequest, new InvalidOperationException("inner text"), "height is over the limit"));

        var result = await PreviewAsync();

        var error = Assert.IsType<ErrorResponseModel>(result.Value);
        Assert.Equal(RefusedMessage, error.Error);
        Assert.Equal("height is over the limit", error.Details);
        Assert.Null(error.StackTrace);
        Assert.DoesNotContain("inner text", Body(result));
        Assert.DoesNotContain("status 400", Body(result));
        Assert.NotEqual(UnavailableMessage, error.Error);
    }

    [Fact]
    public async Task OtherFailures_AreNotAnsweredHere()
    {
        _helper.Setup(h => h.GenerateBase64ImageAsync(It.IsAny<ChartRequestModel>(), It.IsAny<bool>())).ThrowsAsync(new InvalidOperationException("The chart template has an error."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateController().GenerateBase64Async(new ChartPreviewRequestModel()));
    }
    #endregion
}
