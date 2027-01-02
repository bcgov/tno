using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using TNO.Core.Http;
using TNO.TemplateEngine;
using TNO.TemplateEngine.Charts;
using TNO.TemplateEngine.Config;
using TNO.TemplateEngine.Models.Charts;
using TNO.TemplateEngine.Models.Reports;
using ReportModels = TNO.API.Areas.Services.Models.Report;

namespace TNO.Test.Services.Reporting;

/// <summary>
/// The report engine asks the Charts API to draw each chart: what it sends, and what a report
/// holds when the chart cannot be drawn.
/// </summary>
public class ChartRenderRequestTest
{
    #region Variables
    const string Image = "data:image/png;base64,AAAA";
    const string ApiKey = "local-charts-key-0123456789-abcdefghij";
    const string Marker = "mmi:sentiment:v1|#0a0|gold|rgb(200, 0, 0)";

    /// <summary>
    /// The sentiment colour script that stored chart data may hold.
    /// </summary>
    const string StoredScript = "(ctx,options) => {{ const index = ctx.dataIndex; const value = ctx.dataset.data[index]; if (typeof value === 'number') return value === null ? null : value > 0 ? 'green' : value === 0 ? 'gold' : 'red'; }}";

    readonly Mock<IHttpRequestClient> http = new();
    readonly List<SentRequest> requests = new();
    readonly RecordingLogger logger = new();
    readonly ChartsOptions chartsOptions = new() { Url = new Uri("http://charts.test:8080") };
    readonly Mock<ICompiledTemplate<ReportEngineContentModel>> reportTemplate = new();
    Func<SentRequest, HttpResponseMessage> respond = _ => Answer(HttpStatusCode.OK, Image);
    #endregion

    #region Constructors
    public ChartRenderRequestTest()
    {
        http.Setup(h => h.PostAsync(It.IsAny<Uri>(), It.IsAny<HttpContent?>()))
            .Returns((Uri url, HttpContent? content) => SendAsync(url, null, content));
        http.Setup(h => h.SendAsync(It.IsAny<Uri>(), It.IsAny<HttpMethod>(), It.IsAny<HttpRequestHeaders>(), It.IsAny<HttpContent?>(), It.IsAny<string?>()))
            .Returns((Uri url, HttpMethod method, HttpRequestHeaders headers, HttpContent? content, string? etag) => SendAsync(url, headers, content));
    }
    #endregion

    #region Helpers
    private sealed record SentRequest(Uri Url, IReadOnlyDictionary<string, string[]> Headers, string Body);

    private sealed class RecordingLogger : ILogger<ReportEngine>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this.Entries.Add((logLevel, formatter(state, exception), exception));
        }

        /// <summary>
        /// Everything written, including the full text of each exception.
        /// </summary>
        public string Text => String.Join("\n", this.Entries.Select(e => $"{e.Level} {e.Message} {e.Exception}"));
    }

    private async Task<HttpResponseMessage> SendAsync(Uri url, HttpRequestHeaders? headers, HttpContent? content)
    {
        var sent = new SentRequest(
            url,
            headers?.ToDictionary(h => h.Key, h => h.Value.ToArray()) ?? new Dictionary<string, string[]>(),
            content == null ? "" : await content.ReadAsStringAsync());
        requests.Add(sent);
        return respond(sent);
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body) };

    private ReportEngine Engine()
    {
        var reportEngineContent = new Mock<ITemplateEngine<ReportEngineContentModel>>();
        reportEngineContent.Setup(e => e.GetOrAddTemplateInMemory(It.IsAny<string>(), It.IsAny<string>())).Returns(reportTemplate.Object);
        return new ReportEngine(
            reportEngineContent.Object,
            Mock.Of<ITemplateEngine<ReportEngineAVOverviewModel>>(),
            Mock.Of<ITemplateEngine<ChartEngineContentModel>>(),
            Mock.Of<ITemplateEngine<ReportEngineDataModel<dynamic>>>(),
            http.Object,
            Options.Create(new TemplateOptions()),
            Options.Create(chartsOptions),
            Options.Create(new AzureOptions()),
            Options.Create(new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Mock.Of<IAIAgentService>(),
            Mock.Of<IReportAIResultStore>(),
            Mock.Of<IReportEvidenceProvider>(),
            logger);
    }

    private static ChartRequestModel Chart(string chartData) => new(new ChartEngineContentModel { Id = 3 }, chartData);

    private static string ChartData(string backgroundColor, string? borderColor = null)
    {
        var dataset = new JsonObject { ["label"] = "Average Sentiment", ["data"] = new JsonArray(2, 0, -1, null), ["backgroundColor"] = backgroundColor };
        if (borderColor != null) dataset["borderColor"] = borderColor;
        return new JsonObject { ["labels"] = new JsonArray("A", "B", "C", "D"), ["datasets"] = new JsonArray(dataset) }.ToJsonString();
    }

    private JsonNode PostedDataset(int index = 0) => JsonNode.Parse(Assert.Single(requests).Body)!["datasets"]![index]!;

    private static string[] Strings(JsonNode? node) => node!.AsArray().Select(v => v!.GetValue<string>()).ToArray();
    #endregion

    #region Caller key
    [Fact]
    public async Task ApiKey_WhenConfigured_IsSentInTheHeader()
    {
        chartsOptions.ApiKey = ApiKey;

        var image = await Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0")));

        Assert.Equal(Image, image);
        var request = Assert.Single(requests);
        Assert.Equal(new[] { ApiKey }, request.Headers["X-Charts-Key"]);
        Assert.Equal("charts.test", request.Url.Host);
        Assert.Equal("/base64/bar", request.Url.AbsolutePath.TrimEnd('/'));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n")]
    [InlineData(" \r\n\t")]
    public async Task ApiKey_WhenNotConfigured_SendsNoHeader(string apiKey)
    {
        chartsOptions.ApiKey = apiKey;

        var image = await Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0")));

        Assert.Equal(Image, image);
        Assert.Empty(Assert.Single(requests).Headers);
    }

    [Theory]
    [InlineData(ApiKey + "\n")]
    [InlineData(ApiKey + "\r\n")]
    [InlineData("  " + ApiKey + " \t")]
    [InlineData("\n" + ApiKey + "\n\n")]
    public async Task ApiKey_WithWhitespaceAroundIt_IsSentWithoutIt(string apiKey)
    {
        chartsOptions.ApiKey = apiKey;

        var image = await Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0")));

        Assert.Equal(Image, image);
        Assert.Equal(new[] { ApiKey }, Assert.Single(requests).Headers["X-Charts-Key"]);
    }

    [Fact]
    public async Task ApiKey_IsNotInTheUrl()
    {
        chartsOptions.ApiKey = ApiKey;

        await Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0")));

        Assert.DoesNotContain(ApiKey, Assert.Single(requests).Url.AbsoluteUri);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ApiKey_IsNotWrittenToTheLog(HttpStatusCode status)
    {
        chartsOptions.ApiKey = ApiKey;
        respond = _ => Answer(status, status == HttpStatusCode.OK ? Image : "{\"error\":\"unauthorized\"}");

        var exception = await Record.ExceptionAsync(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.DoesNotContain(ApiKey, logger.Text);
        Assert.DoesNotContain(ApiKey, exception?.ToString() ?? "");
    }

    [Fact]
    public async Task ApiKey_ThatCannotBeAHeaderValue_IsAChartThatCannotBeDrawn_AndIsNotDisclosed()
    {
        chartsOptions.ApiKey = ApiKey + "\nsecond-line";

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Null(exception.StatusCode);
        Assert.Empty(requests);
        Assert.DoesNotContain(ApiKey, exception.ToString());
    }
    #endregion

    #region Colours
    [Fact]
    public async Task SentimentMarker_BecomesAColourForEachValue()
    {
        await Engine().GenerateBase64ImageAsync(Chart(ChartData(Marker, Marker)));

        var expected = new[] { "#0a0", "gold", "rgb(200, 0, 0)", "gold" };
        Assert.Equal(expected, Strings(PostedDataset()["backgroundColor"]));
        Assert.Equal(expected, Strings(PostedDataset()["borderColor"]));
    }

    [Fact]
    public async Task StoredSentimentScript_BecomesAColourForEachValue()
    {
        await Engine().GenerateBase64ImageAsync(Chart(ChartData(StoredScript)));

        Assert.Equal(new[] { "green", "gold", "red", "gold" }, Strings(PostedDataset()["backgroundColor"]));
    }

    [Fact]
    public async Task SentimentMarker_IsExpandedForEachDatasetFromItsOwnValues()
    {
        var chartData = $$"""
            {"labels":["A","B"],"datasets":[
                {"label":"One","data":[1,-1],"backgroundColor":"{{Marker}}"},
                {"label":"Two","data":[0],"backgroundColor":"{{Marker}}"},
                {"label":"Three","backgroundColor":"{{Marker}}"},
                {"label":"Four","data":[4,5],"backgroundColor":["#111","#222"]}]}
            """;

        await Engine().GenerateBase64ImageAsync(Chart(chartData));

        Assert.Equal(new[] { "#0a0", "rgb(200, 0, 0)" }, Strings(PostedDataset(0)["backgroundColor"]));
        Assert.Equal(new[] { "gold" }, Strings(PostedDataset(1)["backgroundColor"]));
        Assert.Empty(Strings(PostedDataset(2)["backgroundColor"]));
        Assert.Equal(new[] { "#111", "#222" }, Strings(PostedDataset(3)["backgroundColor"]));
    }

    [Fact]
    public async Task ChartData_KeepsEveryOtherProperty_WhenColoursAreExpanded()
    {
        var chartData = $$"""
            {
              "labels": ["Coût", "B", "C"],
              "title": {"text": "Tonalité", "weight": 1.50},
              "datasets": [
                {
                  "label": "Average Sentiment",
                  "data": [2, 0.0, -1e0],
                  "backgroundColor": "{{Marker}}",
                  "borderColor": ["#111"],
                  "tension": 0.4,
                  "stack": "a",
                  "order": 2,
                  "hidden": false,
                  "parsing": {"yAxisKey": "value", "keys": [1, null, "x"]},
                  "pointStyle": null
                }
              ],
              "annotations": [{"at": 3, "note": "added by the template"}]
            }
            """;

        await Engine().GenerateBase64ImageAsync(Chart(chartData));

        var expected = JsonNode.Parse(chartData)!;
        expected["datasets"]![0]!["backgroundColor"] = new JsonArray("#0a0", "gold", "rgb(200, 0, 0)");
        var posted = JsonNode.Parse(Assert.Single(requests).Body)!;
        Assert.True(JsonNode.DeepEquals(expected, posted), posted.ToJsonString());
        // Properties are sent in the order the chart data has them.
        Assert.Equal(
            expected["datasets"]![0]!.AsObject().Select(p => p.Key),
            posted["datasets"]![0]!.AsObject().Select(p => p.Key));
        Assert.Contains("-1e0", Assert.Single(requests).Body);
    }

    [Theory]
    [InlineData("\"#0a0\"")]
    [InlineData("\"rgba(0, 0, 0, 0.5)\"")]
    [InlineData("[\"#111\",\"#222\"]")]
    [InlineData("null")]
    [InlineData("\"mmi:sentiment:v1|#0a0|gold\"")]
    [InlineData("\"mmi:sentiment:v1|#0a0|gold|not a colour\"")]
    [InlineData("\"a value that is not a colour\"")]
    [InlineData("{\"type\":\"pattern\"}")]
    [InlineData("7")]
    public async Task ChartData_WithoutSentimentColours_IsSentUnchanged(string backgroundColor)
    {
        var chartData = $$"""{"labels":["A"],"datasets":[{"label":"Story Count","data":[4],"backgroundColor":{{backgroundColor}},"extra":true}]}""";

        await Engine().GenerateBase64ImageAsync(Chart(chartData));

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(chartData), JsonNode.Parse(Assert.Single(requests).Body)));
    }

    [Theory]
    [InlineData("""{"labels":[]}""")]
    [InlineData("""{"labels":["A"],"datasets":null}""")]
    [InlineData("""{"labels":["A"],"datasets":[]}""")]
    public async Task ChartData_WithoutDatasets_IsSentUnchanged(string chartData)
    {
        await Engine().GenerateBase64ImageAsync(Chart(chartData));

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(chartData), JsonNode.Parse(Assert.Single(requests).Body)));
    }
    #endregion

    #region Answer
    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task AnswerThatIsNotASuccess_IsAChartThatCannotBeDrawn(HttpStatusCode status)
    {
        respond = _ => Answer(status, "{\"error\":\"the chart was not drawn\"}");

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Equal(status, exception.StatusCode);
        Assert.DoesNotContain("the chart was not drawn", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"error\":\"the chart was not drawn\"}")]
    [InlineData("<html><body>Service</body></html>")]
    [InlineData("data:text/html;base64,AAAA")]
    [InlineData(" data:image/png;base64,AAAA")]
    public async Task SuccessWithoutAnImage_IsAChartThatCannotBeDrawn(string body)
    {
        respond = _ => Answer(HttpStatusCode.OK, body);

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Equal(HttpStatusCode.OK, exception.StatusCode);
    }

    [Fact]
    public async Task Detail_IsTheReasonGivenWithStatus400()
    {
        respond = _ => Answer(HttpStatusCode.BadRequest, "{\"error\":\"options.plugins.datalabels.formatter is not a known formatter\",\"field\":\"options\"}");

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Equal("options.plugins.datalabels.formatter is not a known formatter", exception.Detail);
        Assert.DoesNotContain(exception.Detail, exception.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "")]
    [InlineData(HttpStatusCode.BadRequest, "   ")]
    [InlineData(HttpStatusCode.BadRequest, "the chart was not drawn")]
    [InlineData(HttpStatusCode.BadRequest, "<html><body>Bad Request</body></html>")]
    [InlineData(HttpStatusCode.BadRequest, "{\"message\":\"the chart was not drawn\"}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"Error\":\"the chart was not drawn\"}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":{\"text\":\"the chart was not drawn\"}}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":400}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":null}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"\"}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\" \\r\\n\\t \"}")]
    [InlineData(HttpStatusCode.BadRequest, "[\"error\"]")]
    [InlineData(HttpStatusCode.BadRequest, "\"error\"")]
    [InlineData(HttpStatusCode.Unauthorized, "{\"error\":\"unauthorized\"}")]
    [InlineData(HttpStatusCode.NotFound, "{\"error\":\"the chart was not drawn\"}")]
    [InlineData(HttpStatusCode.InternalServerError, "{\"error\":\"the chart was not drawn\"}")]
    [InlineData(HttpStatusCode.OK, "{\"error\":\"the chart was not drawn\"}")]
    public async Task Detail_IsAbsent_WhenNoReasonIsGivenWithStatus400(HttpStatusCode status, string body)
    {
        respond = _ => Answer(status, body);

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Equal(status, exception.StatusCode);
        Assert.Null(exception.Detail);
    }

    [Fact]
    public async Task Detail_HasNoControlCharacters()
    {
        respond = _ => Answer(HttpStatusCode.BadRequest, "{\"error\":\"\\n  width\\r\\n is over\\u0007 the limit\\t\\u0085 of 4000\\u0000 \"}");

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Equal("width is over the limit of 4000", exception.Detail);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(301)]
    [InlineData(5000)]
    public async Task Detail_IsAtMost300Characters(int length)
    {
        respond = _ => Answer(HttpStatusCode.BadRequest, JsonSerializer.Serialize(new { error = new string('a', length) }));

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Equal(new string('a', 300), exception.Detail);
    }

    [Fact]
    public async Task Detail_DoesNotEndWithHalfOfACharacterPair()
    {
        // The 300th and 301st characters are one pair.
        respond = _ => Answer(HttpStatusCode.BadRequest, JsonSerializer.Serialize(new { error = new string('a', 299) + "\U0001F4CA and more" }));

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Equal(new string('a', 299), exception.Detail);
    }

    [Fact]
    public void Detail_GivenDirectly_IsCleanedAndBounded()
    {
        var exception = new ChartRenderException(HttpStatusCode.BadRequest, detail: "first\nsecond" + new string('b', 400));

        Assert.Equal(ChartRenderException.MaxDetailLength, exception.Detail!.Length);
        Assert.StartsWith("firstsecondb", exception.Detail);
    }

    [Fact]
    public async Task NoAnswer_IsAChartThatCannotBeDrawn()
    {
        var failure = new HttpRequestException("Connection refused");
        respond = _ => throw failure;

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Null(exception.StatusCode);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task AnswerThatTakesTooLong_IsAChartThatCannotBeDrawn()
    {
        respond = _ => throw new TaskCanceledException("The request timed out");

        var exception = await Assert.ThrowsAsync<ChartRenderException>(() => Engine().GenerateBase64ImageAsync(Chart(ChartData("#0a0"))));

        Assert.Null(exception.StatusCode);
    }
    #endregion

    #region Report
    const int ReportId = 7;
    const long InstanceId = 21;
    const int SectionId = 10;
    const string SectionName = "analytics";

    private static ReportModels.ReportModel Report(params int[] chartIds)
    {
        return new ReportModels.ReportModel
        {
            Id = ReportId,
            Name = "Weekly coverage",
            Template = new ReportModels.ReportTemplateModel { Id = 4, ReportType = Entities.ReportType.Content, Body = "body" },
            Sections =
            [
                new ReportModels.ReportSectionModel
                {
                    Id = SectionId,
                    Name = SectionName,
                    IsEnabled = true,
                    SectionType = Entities.ReportSectionType.MediaAnalytics,
                    ChartTemplates = chartIds.Select(id => new ReportModels.ChartTemplateModel { Id = id, Name = $"chart {id}" }).ToArray(),
                },
            ],
        };
    }

    /// <summary>
    /// Section data in which every chart already has its data, each with its id as the only
    /// value so that a request can be matched to its chart.
    /// </summary>
    private static Dictionary<string, ReportSectionModel> SectionContent(params int[] chartIds)
    {
        return new Dictionary<string, ReportSectionModel>
        {
            [SectionName] = new ReportSectionModel
            {
                Id = SectionId,
                Name = SectionName,
                ChartData = chartIds.ToDictionary(id => id, id => JsonDocument.Parse($$"""{"labels":["A"],"datasets":[{"label":"Story Count","data":[{{id}}]}]}""")),
            },
        };
    }

    private static int ChartOf(SentRequest request) => (int)JsonNode.Parse(request.Body)!["datasets"]![0]!["data"]![0]!.GetValue<double>();

    private Task<string> GenerateBodyAsync(string templateOutput, params int[] chartIds)
    {
        reportTemplate.Setup(t => t.RunAsync(It.IsAny<Action<ReportEngineContentModel>>())).ReturnsAsync(templateOutput);
        return Engine().GenerateReportBodyAsync(
            Report(chartIds),
            new TNO.API.Areas.Services.Models.ReportInstance.ReportInstanceModel { Id = InstanceId, ReportId = ReportId },
            SectionContent(chartIds),
            (_, _) => Task.FromResult(new Dictionary<string, ReportSectionModel>()),
            (_, _, _, _) => Task.FromResult(Enumerable.Empty<PreviousReportModel>()),
            _ => Task.FromResult<TNO.API.Areas.Services.Models.LLM.LLMModel?>(null));
    }

    [Fact]
    public async Task Report_WithAChartThatCannotBeDrawn_HasTheNoticeInThatChartsPlace()
    {
        const string failureText = "the chart was not drawn";
        respond = request => ChartOf(request) == 2 ? Answer(HttpStatusCode.InternalServerError, $"{{\"error\":\"{failureText}\"}}") : Answer(HttpStatusCode.OK, Image);
        var template = "<h1>Weekly coverage</h1>"
            + "<img alt=\"By source\" src=\"[[chart-10-1]]\" />"
            + "<p>Between the charts.</p>"
            + "<img src='[[chart-10-2]]' alt='Stories > 10'>"
            + "<p>After the charts.</p>"
            + "<img alt=\"By day\" src=\"[[chart-10-3]]\" />";

        var body = await GenerateBodyAsync(template, 1, 2, 3);

        Assert.Equal(
            "<h1>Weekly coverage</h1>"
            + $"<img alt=\"By source\" src=\"{Image}\" />"
            + "<p>Between the charts.</p>"
            + ChartUnavailableNotice.Html
            + "<p>After the charts.</p>"
            + $"<img alt=\"By day\" src=\"{Image}\" />",
            body);
        Assert.Equal(3, requests.Count);
        Assert.DoesNotContain("[[chart-", body);
        Assert.DoesNotContain(failureText, body);
        Assert.DoesNotContain("Stories > 10", body);
    }

    [Fact]
    public async Task Report_WithAChartThatCannotBeDrawn_LogsWhichChart()
    {
        respond = request => ChartOf(request) == 2 ? Answer(HttpStatusCode.ServiceUnavailable, "") : Answer(HttpStatusCode.OK, Image);

        await GenerateBodyAsync("<img src=\"[[chart-10-1]]\"><img src=\"[[chart-10-2]]\">", 1, 2);

        var error = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.IsType<ChartRenderException>(error.Exception);
        Assert.Contains($"reportId:{ReportId} ", error.Message);
        Assert.Contains($"instanceId:{InstanceId} ", error.Message);
        Assert.Contains($"sectionId:{SectionId} ", error.Message);
        Assert.Contains("chartId:2 ", error.Message);
        Assert.Contains("status:503 ", error.Message);
    }

    [Fact]
    public async Task Report_WithAChartTheChartsApiRefuses_LogsTheReasonGiven()
    {
        respond = _ => Answer(HttpStatusCode.BadRequest, "{\"error\":\"width is over the limit\"}");

        var body = await GenerateBodyAsync("<img src=\"[[chart-10-1]]\">", 1);

        var error = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("status:400 detail:width is over the limit", error.Message);
        Assert.Equal(ChartUnavailableNotice.Html, body);
    }

    [Fact]
    public async Task Report_WhenTheChartsApiDoesNotAnswer_HasANoticeForEachChart()
    {
        respond = _ => throw new HttpRequestException("Connection refused");

        var body = await GenerateBodyAsync("<p>One</p><img alt=\"By source\" src=\"[[chart-10-1]]\"><p>Two</p><img alt=\"By day\" src=\"[[chart-10-2]]\"><p>End</p>", 1, 2);

        Assert.Equal($"<p>One</p>{ChartUnavailableNotice.Html}<p>Two</p>{ChartUnavailableNotice.Html}<p>End</p>", body);
        Assert.Equal(2, logger.Entries.Count(e => e.Level == LogLevel.Error));
        Assert.DoesNotContain("Connection refused", body);
    }

    [Fact]
    public async Task Report_WithTheChartOutsideAnImageElement_LeavesNoUid_AndLogsAWarning()
    {
        respond = _ => Answer(HttpStatusCode.BadGateway, "");

        var body = await GenerateBodyAsync("<p>One</p><td background=\"[[chart-10-1]]\">By source</td>", 1);

        Assert.Equal($"<p>One</p><td background=\"{ChartImageSlot.TransparentImage}\">By source</td>", body);
        var warning = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("not in an image element"));
        Assert.Contains($"reportId:{ReportId} ", warning.Message);
        Assert.Contains("chartId:1 ", warning.Message);
    }

    [Fact]
    public async Task Report_WithChartsThatAreDrawn_HasNoNotice()
    {
        var body = await GenerateBodyAsync("<img alt=\"By source\" src=\"[[chart-10-1]]\"><img alt=\"By day\" src=\"[[chart-10-2]]\">", 1, 2);

        Assert.Equal($"<img alt=\"By source\" src=\"{Image}\"><img alt=\"By day\" src=\"{Image}\">", body);
        Assert.Empty(Regex.Matches(body, "chart-unavailable"));
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Error);
    }
    #endregion
}
