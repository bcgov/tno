using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.Core.Http;
using TNO.Core.Reporting;
using TNO.Core.Storage;
using TNO.TemplateEngine.Config;
using TNO.TemplateEngine.Models;
using TNO.API.Models.Charts;
using TNO.TemplateEngine.Charts;
using TNO.TemplateEngine.Models.Charts;
using TNO.TemplateEngine.Models.Charts.Options;
using TNO.TemplateEngine.Models.Reports;

namespace TNO.TemplateEngine;

/// <summary>
/// ReportEngine class, provides a centralize collection of methods to generate reports and charts.
/// </summary>
public partial class ReportEngine : IReportEngine
{
    #region Variables
    /// <summary>
    /// An &lt;img&gt; tag whose 'src' is an inline base64 data URI. The payload is worth hundreds of
    /// kilobytes of prompt and carries nothing the model can read, so the whole tag is dropped.
    /// </summary>
    [GeneratedRegex("<img\\b[^>]*?\\bsrc\\s*=\\s*(?:\"\\s*data:[^\"]*?;base64,[^\"]*\"|'\\s*data:[^']*?;base64,[^']*')[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Base64ImageTagRegex();

    /// <summary>
    /// Any inline base64 payload the tag pattern does not cover - an unquoted 'src', a CSS
    /// url(), a markdown image. Only the payload is dropped, so the surrounding markup still
    /// tells the model an image was there.
    /// </summary>
    [GeneratedRegex("data:[\\w.+-]+/[\\w.+-]+;base64,[A-Za-z0-9+/=]+", RegexOptions.IgnoreCase)]
    private static partial Regex Base64DataUriRegex();

    /// <summary>
    /// The header that carries the key shared with the Charts API.
    /// </summary>
    private const string ChartsKeyHeader = "X-Charts-Key";

    /// <summary>
    /// Whether this process has logged that no Charts API key is configured.
    /// </summary>
    private static int _chartsKeyMissingLogged;

    /// <summary>
    /// The dataset properties that may hold a colour for each value.
    /// </summary>
    private static readonly string[] SentimentColorProperties = ["backgroundColor", "borderColor"];
    #endregion

    #region Properties
    /// <summary>
    /// get - Report template engine for content.
    /// </summary>
    protected ITemplateEngine<ReportEngineContentModel> ReportEngineContent { get; }

    /// <summary>
    /// get - Report template engine for evening overview.
    /// </summary>
    protected ITemplateEngine<ReportEngineAVOverviewModel> ReportEngineAVOverview { get; }

    /// <summary>
    /// get - Chart template engine for content.
    /// </summary>
    protected ITemplateEngine<ChartEngineContentModel> ChartEngineContent { get; }

    /// <summary>
    /// get - Report template engine for random data.
    /// </summary>
    protected ITemplateEngine<ReportEngineDataModel<dynamic>> ReportEngineData { get; }

    /// <summary>
    /// get - HTTP client.
    /// </summary>
    protected IHttpRequestClient HttpClient { get; }

    /// <summary>
    /// get - Template options.
    /// </summary>
    protected TemplateOptions TemplateOptions { get; }

    /// <summary>
    /// get - Charts options.
    /// </summary>
    protected ChartsOptions ChartsOptions { get; }

    /// <summary>
    /// get - Azure options.
    /// </summary>
    protected AzureOptions AzureOptions { get; }

    /// <summary>
    /// get - AI agent service.
    /// </summary>
    protected IAIAgentService AIAgentService { get; }

    /// <summary>
    /// get - Stores generated AI section results so an unchanged manifest is generated once.
    /// </summary>
    protected IReportAIResultStore AIResultStore { get; }

    /// <summary>
    /// get - Provides the analysis evidence report synthesis reads.
    /// </summary>
    protected IReportEvidenceProvider EvidenceProvider { get; }

    /// <summary>
    /// get - Serialization options.
    /// </summary>
    protected JsonSerializerOptions SerializerOptions { get; }

    /// <summary>
    /// get - logger
    /// </summary>
    protected ILogger<ReportEngine> Logger { get; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a ReportEngine object, initializes with specified parameters.
    /// </summary>
    /// <param name="reportEngineContent"></param>
    /// <param name="reportEngineAVOverview"></param>
    /// <param name="chartEngineContent"></param>
    /// <param name="reportEngineData"></param>
    /// <param name="httpClient"></param>
    /// <param name="templateOptions"></param>
    /// <param name="chartsOptions"></param>
    /// <param name="azureOptions"></param>
    /// <param name="serializerOptions"></param>
    /// <param name="aiAgentService"></param>
    /// <param name="aiResultStore"></param>
    /// <param name="evidenceProvider"></param>
    /// <param name="logger"></param>
    public ReportEngine(
        ITemplateEngine<ReportEngineContentModel> reportEngineContent,
        ITemplateEngine<ReportEngineAVOverviewModel> reportEngineAVOverview,
        ITemplateEngine<ChartEngineContentModel> chartEngineContent,
        ITemplateEngine<ReportEngineDataModel<dynamic>> reportEngineData,
        IHttpRequestClient httpClient,
        IOptions<TemplateOptions> templateOptions,
        IOptions<ChartsOptions> chartsOptions,
        IOptions<AzureOptions> azureOptions,
        IOptions<JsonSerializerOptions> serializerOptions,
        IAIAgentService aiAgentService,
        IReportAIResultStore aiResultStore,
        IReportEvidenceProvider evidenceProvider,
        ILogger<ReportEngine> logger)
    {
        this.AIResultStore = aiResultStore;
        this.EvidenceProvider = evidenceProvider;
        this.ReportEngineContent = reportEngineContent;
        this.ReportEngineAVOverview = reportEngineAVOverview;
        this.ChartEngineContent = chartEngineContent;
        this.ReportEngineData = reportEngineData;
        this.HttpClient = httpClient;
        this.TemplateOptions = templateOptions.Value;
        this.ChartsOptions = chartsOptions.Value;
        this.AzureOptions = azureOptions.Value;
        this.SerializerOptions = serializerOptions.Value;
        this.AIAgentService = aiAgentService;
        this.Logger = logger;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Makes a request to Elasticsearch if required to fetch content.
    /// Generate the Chart JSON for the specified 'model' containing a template and content.
    /// If the model includes a Filter it will make a request to Elasticsearch.
    /// </summary>
    /// <param name="model"></param>
    /// <param name="isPreview"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<ChartResultModel> GenerateJsonAsync(
        ChartRequestModel model,
        bool isPreview = false)
    {
        var key = (isPreview ? "PREVIEW" : "FINAL") + $"-chart-template-{model.ChartTemplate.Id}";
        var template = this.ChartEngineContent.GetOrAddTemplateInMemory(key, model.ChartTemplate.Template);

        var json = await template.RunAsync(instance =>
        {
            instance.Model = model.ChartTemplate;
            instance.Content = model.ChartTemplate.Content;
            instance.Settings = model.ChartTemplate.Settings;
            instance.SectionSettings = model.ChartTemplate.SectionSettings;
            instance.Sections = model.ChartTemplate.Sections;
            instance.ChartAggregations = model.ChartTemplate.ChartAggregations;
        });

        return new ChartResultModel(json);
    }

    /// <summary>
    /// Order the content based on the session field.
    /// </summary>
    /// <param name="content"></param>
    /// <param name="sortBy"></param>
    /// <param name="direction"></param>
    /// <returns>Ordered Content</returns>
    public IEnumerable<ContentModel> OrderBySectionField(IEnumerable<ContentModel> content, string sortBy, string? direction)
    {
        // If you edit this function, also edit the related function in ReportService.OrderBySectionField
        IEnumerable<ContentModel> results;

        if (direction == "desc")
        {
            results = sortBy switch
            {
                "Headline" => content.OrderByDescending(c => c.Headline),
                "PublishedOn" => content.OrderByDescending(c => c.PublishedOn),
                "MediaType" => content.OrderByDescending(c => c.MediaType?.Name),
                "Series" => content.OrderByDescending(c => c.Series?.Name),
                "Source" => content.OrderByDescending(c => c.Source?.SortOrder).ThenByDescending(c => c.OtherSource),
                "Sentiment" => content.OrderByDescending(c => c.TonePools.Select(s => s.Value).Sum(v => v)), // TODO: Support custom sentiment.
                "Byline" => content.OrderByDescending(c => c.Byline),
                "Contributor" => content.OrderByDescending(c => c.Contributor?.Name),
                "Topic" => content.OrderByDescending(c => string.Join(",", c.Topics.Select(x => x.Name) ?? Array.Empty<string>())),
                _ => content.OrderByDescending(c => c.SortOrder),
            };
        }
        else
        {
            results = sortBy switch
            {
                "Headline" => content.OrderBy(c => c.Headline),
                "PublishedOn" => content.OrderBy(c => c.PublishedOn),
                "MediaType" => content.OrderBy(c => c.MediaType?.Name),
                "Series" => content.OrderBy(c => c.Series?.Name),
                "Source" => content.OrderBy(c => c.Source?.SortOrder).ThenBy(c => c.OtherSource),
                "Sentiment" => content.OrderBy(c => c.TonePools.Select(s => s.Value).Sum(v => v)), // TODO: Support custom sentiment.
                "Byline" => content.OrderBy(c => c.Byline),
                "Contributor" => content.OrderBy(c => c.Contributor?.Name),
                "Topic" => content.OrderBy(c => string.Join(",", c.Topics.Select(x => x.Name) ?? Array.Empty<string>())),
                _ => content.OrderBy(c => c.SortOrder),
            };
        }

        var sortOrder = 0;
        return results.Select(c =>
        {
            c.SortOrder = sortOrder++;
            return c;
        }).ToArray();
    }

    /// <summary>
    /// Executes the chart template provided to generate JSON, which is then sent with a request to the Charts API to generate a base64 image.
    /// </summary>
    /// <param name="model"></param>
    /// <param name="isPreview"></param>
    /// <returns>Returns the base64 image from the Charts API.</returns>
    public async Task<string> GenerateBase64ImageAsync(
        ChartRequestModel model,
        bool isPreview = false)
    {
        // Get the Chart JSON data.
        var data = model.ChartData ?? (await this.GenerateJsonAsync(model, isPreview)).Json;
        var dataJson = data.ToJson();
        var dataModel = JsonSerializer.Deserialize<ChartDataModel>(dataJson, this.SerializerOptions);

        // If chart settings require auto scale
        if (model.ChartTemplate.SectionSettings.ScaleCalcMax.HasValue)
        {
            // Determine the maximum scale and add the auto max to it.
            var max = dataModel?.Datasets.Length > 0 ? dataModel?.Datasets.Max(ds => ds.Data.Length > 0 ? ds.Data.Max(v => v ?? 0) : 0) : null;
            if (max.HasValue)
            {
                var sectionJsonText = model.ChartTemplate.SectionSettings.Options.ToJson();
                if (sectionJsonText != "{}")
                {
                    var chartOptions = JsonSerializer.Deserialize<ChartOptionsModel>(model.ChartTemplate.SectionSettings.Options);
                    if (chartOptions != null)
                    {
                        var suggestedMax = (int)max + model.ChartTemplate.SectionSettings.ScaleCalcMax.Value;
                        chartOptions.Scales.X.SuggestedMax = suggestedMax;
                        chartOptions.Scales.Y.SuggestedMax = suggestedMax;
                        model.ChartTemplate.SectionSettings.Options = JsonSerializer.SerializeToDocument(chartOptions, this.SerializerOptions);
                    }
                }
            }
        }
        if (dataModel != null && model.ChartTemplate.SectionSettings.AutoResize == true && ShouldResize(dataModel, model.ChartTemplate.SectionSettings, 30))
        {
            // If the chart should be resized, calculate the new size and update the options.
            UpdateChartSize(dataModel, model.ChartTemplate.SectionSettings, 30);
        }

        var optionsJson = model.ChartTemplate.SectionSettings.Options != null ? JsonSerializer.Serialize(MergeChartOptions(model.ChartTemplate.Settings, model.ChartTemplate.SectionSettings)) : "{}";
        // Modify the chart options based on section settings.
        var optionsBase64 = ReportExtensions.EncodeChartOptions(optionsJson);

        // Send request to Charts API to generate base64
        var body = new StringContent(ExpandSentimentColors(dataJson), Encoding.UTF8, System.Net.Mime.MediaTypeNames.Application.Json);
        var width = model.ChartTemplate.SectionSettings.Width.HasValue ? $"width={model.ChartTemplate.SectionSettings.Width.Value}" : "";
        var height = model.ChartTemplate.SectionSettings.Height.HasValue ? $"{(String.IsNullOrWhiteSpace(width) ? "" : "&")}height={model.ChartTemplate.SectionSettings.Height.Value}" : "";
        var url = this.ChartsOptions.Url.Append(
            this.ChartsOptions.Base64Path,
            model.ChartTemplate.SectionSettings.ChartType ?? "bar",
            $"?{width}{height}&options={optionsBase64}");

        HttpResponseMessage response;
        try
        {
            response = await this.PostToChartsApiAsync(url, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // The Charts API could not be reached, or did not answer in time.
            throw new ChartRenderException(null, ex);
        }

        using (response)
        {
            // Only an image is a chart. Any other answer is a chart that could not be drawn.
            var answer = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw ChartRenderException.FromAnswer(response.StatusCode, answer);
            if (!answer.StartsWith("data:image/", StringComparison.Ordinal)) throw new ChartRenderException(response.StatusCode);

            this.Logger.LogDebug("Chart generated, chartTemplateId:{templateId}", model.ChartTemplate.Id);
            return answer;
        }
    }

    /// <summary>
    /// Post the chart data to the Charts API. The shared key is sent in a header when one is
    /// configured, without the whitespace around it: a key read from a file usually ends with a
    /// line break. A key that is empty or only whitespace is no key, and no header is sent.
    /// The key is never written to a log.
    /// </summary>
    /// <param name="url"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    private async Task<HttpResponseMessage> PostToChartsApiAsync(Uri url, HttpContent content)
    {
        var apiKey = this.ChartsOptions.ApiKey?.Trim();
        if (String.IsNullOrEmpty(apiKey))
        {
            if (Interlocked.Exchange(ref _chartsKeyMissingLogged, 1) == 0)
                this.Logger.LogWarning("Charts:ApiKey is not configured, requests to the Charts API are sent without the {header} header", ChartsKeyHeader);
            return await this.HttpClient.PostAsync(url, content);
        }

        using var message = new HttpRequestMessage();
        try
        {
            message.Headers.Add(ChartsKeyHeader, apiKey);
        }
        catch (FormatException)
        {
            // The reason is stated without the value, so the key stays out of the log.
            throw new ChartRenderException(null, new InvalidOperationException("The Charts:ApiKey setting holds characters that cannot be sent in a header."));
        }
        return await this.HttpClient.SendAsync(url, HttpMethod.Post, message.Headers, content);
    }

    /// <summary>
    /// Give each dataset whose colours follow the sentiment of its values one colour for each
    /// value. Only a 'backgroundColor' or 'borderColor' that holds a sentiment marker, or the
    /// sentiment colour script stored chart data may hold, is replaced. Every other property of
    /// the chart data is kept as it is.
    /// </summary>
    /// <param name="dataJson">The chart data.</param>
    /// <returns>The chart data to send to the Charts API.</returns>
    private static string ExpandSentimentColors(string dataJson)
    {
        try
        {
            var root = JsonNode.Parse(dataJson);
            if (root is not JsonObject chart || chart["datasets"] is not JsonArray datasets) return dataJson;

            var expanded = false;
            foreach (var dataset in datasets.OfType<JsonObject>())
            {
                double?[]? values = null;
                foreach (var property in SentimentColorProperties)
                {
                    if (dataset[property] is not JsonValue color
                        || !color.TryGetValue<string>(out var text)
                        || !ChartColors.TryParseSentiment(text, out var palette)) continue;

                    values ??= dataset["data"] is JsonArray data
                        ? data.Select(value => value is JsonValue number && number.TryGetValue<double>(out var result) ? result : (double?)null).ToArray()
                        : [];
                    dataset[property] = new JsonArray(ChartColors.Expand(palette, values).Select(c => (JsonNode?)JsonValue.Create(c)).ToArray());
                    expanded = true;
                }
            }

            return expanded ? root.ToJsonString() : dataJson;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            // Chart data that cannot be read as a tree of properties is sent as it is.
            return dataJson;
        }
    }

    /// <summary>
    /// Determine if the chart should be resized, based on the number of axis labels.
    /// </summary>
    /// <param name="data"></param>
    /// <param name="settings"></param>
    /// <param name="minAxisColumnWidth"></param>
    /// <returns></returns>
    private bool ShouldResize(ChartDataModel data, API.Models.Settings.ChartSectionSettingsModel settings, int minAxisColumnWidth)
    {
        var axisLabelCount = data.Labels.Length;
        var size = settings.IsHorizontal == false ? settings.Height : settings.Width;
        if (size == null || size <= 0 || axisLabelCount <= 0) return false;
        var currentAxisColumnWidth = size / axisLabelCount;
        return currentAxisColumnWidth < minAxisColumnWidth;
    }

    /// <summary>
    /// Resize the chart based on the number of axis labels.
    /// </summary>
    /// <param name="data"></param>
    /// <param name="settings"></param>
    /// <param name="minAxisColumnWidth"></param>
    private static void UpdateChartSize(ChartDataModel data, API.Models.Settings.ChartSectionSettingsModel settings, int minAxisColumnWidth)
    {
        var axisLabelCount = data.Labels.Length;
        var size = settings.IsHorizontal == false ? settings.Height : settings.Width;
        if (size == null || size <= 0 || axisLabelCount <= 0) return;
        var currentAxisColumnWidth = size / axisLabelCount;
        if (currentAxisColumnWidth < minAxisColumnWidth)
        {
            var newSize = minAxisColumnWidth * axisLabelCount;
            var width = settings.IsHorizontal == false ? settings.Width : newSize;
            var height = settings.IsHorizontal == false ? newSize : settings.Height;
            settings.Width = width;
            settings.Height = height;
            settings.AspectRatio = height.HasValue ? null : settings.AspectRatio;
        }
    }

    #region Content
    /// <summary>
    /// Generate the output of the report with the Razor engine.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="reportInstance"></param>
    /// <param name="sectionContent"></param>
    /// <param name="viewOnWebOnly"></param>
    /// <param name="isPreview"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<string> GenerateReportSubjectAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        API.Areas.Services.Models.ReportInstance.ReportInstanceModel? reportInstance,
        Dictionary<string, ReportSectionModel> sectionContent,
        bool viewOnWebOnly = false,
        bool isPreview = false)
    {
        if (report.Template == null) throw new InvalidOperationException("Report template is missing from model");
        if (report.Template.ReportType != Entities.ReportType.Content) throw new InvalidOperationException("The report does not use a evening overview template.");

        // The subject template still runs, but a collection-only report is bounded by its headline list.
        if (report.Settings.CollectionOnly) CollectionOnlyReport.Validate(sectionContent.Values);
        else if (!viewOnWebOnly) ReportSizeValidator.Validate(sectionContent.Values);
        var key = (isPreview ? "PREVIEW" : "FINAL") + $"-report-template-{report.Template.Id}-subject";
        var template = this.ReportEngineContent.GetOrAddTemplateInMemory(key, report.Template.Subject)
            ?? throw new InvalidOperationException("Template does not exist");

        var model = new ReportEngineContentModel(report, reportInstance, sectionContent, this.TemplateOptions);
        var subject = await template.RunAsync(instance =>
        {
            instance.ReportId = report.Id;
            instance.ReportInstanceId = reportInstance?.Id;
            instance.Model = model;
            instance.Settings = model.Settings;
            instance.Content = model.Content;
            instance.Sections = model.Sections;
            instance.ViewOnWebOnly = viewOnWebOnly;
            instance.OwnerId = model.OwnerId;

            instance.SubscriberAppUrl = this.TemplateOptions.SubscriberAppUrl;
            instance.ViewContentUrl = this.TemplateOptions.ViewContentUrl;
            instance.RequestTranscriptUrl = this.TemplateOptions.RequestTranscriptUrl;
            instance.AddToReportUrl = this.TemplateOptions.AddToReportUrl;
        });

        return subject.RemoveInvalidUtf8Characters().RemoveInvalidUnicodeCharacters();
    }

    private static string? GetFileExtension(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType))
            return null;

        switch (contentType.ToLower())
        {
            case "image/jpeg":
            case "image/jpg":
                return ".jpg";
            case "image/png":
                return ".png";
            case "image/gif":
                return ".gif";
            case "image/bmp":
                return ".bmp";
            case "image/webp":
                return ".webp";
            case "image/tiff":
                return ".tiff";
            default:
                return null; // Unknown or unsupported type
        }
    }

    /// <summary>
    /// Generate the output of the report with the Razor engine.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="reportInstance"></param>
    /// <param name="sectionContent"></param>
    /// <param name="getReportAsync"></param>
    /// <param name="getPreviousReportsAsync"></param>
    /// <param name="getLLMAsync"></param>
    /// <param name="pathToFiles"></param>
    /// <param name="viewOnWebOnly"></param>
    /// <param name="isPreview"></param>
    /// <param name="aiWait">Whether to generate missing AI sections, or leave them pending.</param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<string> GenerateReportBodyAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        API.Areas.Services.Models.ReportInstance.ReportInstanceModel? reportInstance,
        Dictionary<string, ReportSectionModel> sectionContent,
        Func<int, int?, Task<Dictionary<string, ReportSectionModel>>> getReportAsync,
        Func<int, int?, int?, int, Task<IEnumerable<PreviousReportModel>>> getPreviousReportsAsync,
        Func<int, Task<API.Areas.Services.Models.LLM.LLMModel?>> getLLMAsync,
        string? pathToFiles = null,
        bool viewOnWebOnly = false,
        bool isPreview = false,
        AISectionWait aiWait = AISectionWait.Wait)
    {
        if (report.Template == null) throw new InvalidOperationException("Report template is missing from model");
        if (report.Template.ReportType != Entities.ReportType.Content) throw new InvalidOperationException("The report does not use a evening overview template.");

        // A collection-only report never runs its template, images, data or AI sections.
        if (report.Settings.CollectionOnly) return CollectionOnlyReport.Render(report.Name, sectionContent.Values);

        if (!viewOnWebOnly) ReportSizeValidator.Validate(sectionContent.Values);
        var key = (isPreview ? "PREVIEW" : "FINAL") + $"-report-template-{report.Template.Id}-body";
        var template = this.ReportEngineContent.GetOrAddTemplateInMemory(key, report.Template.Body)
            ?? throw new InvalidOperationException("Template does not exist");

        // Only make requests for data and image sections if they will be included in the output.
        // The viewOnWebOnly flag means the email will only include a link to the report.
        if (!viewOnWebOnly)
        {
            await GenerateReportImageSectionsAsync(report, sectionContent, pathToFiles);

            // Perform AI processes on the report.
            await GenerateReportAISectionsAsync(report, reportInstance?.Id, sectionContent, getPreviousReportsAsync, getLLMAsync, aiWait);

            // For each section that is JSON from 3rd party, fetch the JSON and save it.
            await GenerateReportDataSectionsAsync(report, sectionContent);
        }

        var model = new ReportEngineContentModel(report, reportInstance, sectionContent, this.TemplateOptions, pathToFiles);
        var body = await template.RunAsync(instance =>
        {
            instance.ReportId = report.Id;
            instance.ReportInstanceId = reportInstance?.Id;
            instance.Model = model;
            instance.Settings = model.Settings;
            instance.Content = model.Content;
            instance.Sections = model.Sections;
            instance.ViewOnWebOnly = viewOnWebOnly;
            instance.OwnerId = model.OwnerId;

            instance.SubscriberAppUrl = this.TemplateOptions.SubscriberAppUrl;
            instance.ViewContentUrl = this.TemplateOptions.ViewContentUrl;
            instance.RequestTranscriptUrl = this.TemplateOptions.RequestTranscriptUrl;
            instance.AddToReportUrl = this.TemplateOptions.AddToReportUrl;
        });

        if (!viewOnWebOnly)
        {
            var aggregateSection = new Dictionary<string, ReportSectionModel>();
            // Collect all section content for report summary charts.
            report.Sections.Where(section => section.SectionType == Entities.ReportSectionType.Content && section.IsEnabled).ForEach(section =>
            {
                // If the section has content add it to the chart request.
                if (sectionContent.TryGetValue(section.Name, out ReportSectionModel? sectionData) && sectionData != null)
                {
                    aggregateSection.Add(section.Name, sectionData);
                }
            });

            await report.Sections.Where(section => section.SectionType == Entities.ReportSectionType.MediaAnalytics && section.IsEnabled).ForEachAsync(async section =>
            {
                var settings = section.Settings;
                List<ContentModel> content = new();
                var linkedReport = new Dictionary<string, ReportSectionModel>();
                var chartData = sectionContent.TryGetValue(section.Name, out ReportSectionModel? chartSection) ? chartSection?.ChartData : null;

                // A section whose charts have all been computed touches no content.
                if (section.ChartTemplates.Any(chart => chartData?.ContainsKey(chart.Id) != true))
                {
                    // If the section has content add it to the chart request.
                    if (!settings.UseAllContent && sectionContent.TryGetValue(section.Name, out ReportSectionModel? sectionData) && sectionData != null)
                    {
                        content.AddRange(sectionData.Content);
                    }
                    if (section.LinkedReportId.HasValue)
                    {
                        // Make request for linked report content if the current instance doesn't have any content for this section.
                        linkedReport = await getReportAsync(section.LinkedReportId.Value, report.OwnerId);
                    }
                }

                await section.ChartTemplates.ForEachAsync(async chart =>
                {
                    chart.SectionSettings ??= new();
                    chart.SectionSettings.Options = MergeChartOptions(chart.Settings, chart.SectionSettings);
                    // var chartOptions = chart.SectionSettings.Options.ToJson();

                    var uid = ReportSectionModel.GenerateChartUid(section.Id, chart.Id);
                    JsonDocument? data = null;
                    var hasData = chartData?.TryGetValue(chart.Id, out data) == true;
                    this.Logger.LogInformation("Chart data source, reportId:{reportId} instanceId:{instanceId} sectionId:{sectionId} chartId:{chartId} path:{path}", report.Id, reportInstance?.Id, section.Id, chart.Id, hasData ? "aggregation" : "content");
                    var chartModel = hasData
                        ? new ChartEngineContentModel(uid, chart) { ChartData = data }
                        : new ChartEngineContentModel(
                            uid,
                            chart,
                            settings.UseAllContent ? aggregateSection : linkedReport,
                            settings.UseAllContent ? null : content);
                    var chartRequestModel = new ChartRequestModel(chartModel, chartModel.ChartData);
                    string base64Image;
                    try
                    {
                        base64Image = await this.GenerateBase64ImageAsync(chartRequestModel);
                    }
                    catch (ChartRenderException ex)
                    {
                        // The report is still generated, with a notice in the place of this chart.
                        this.Logger.LogError(ex, "Chart could not be rendered, a notice is shown in its place, reportId:{reportId} instanceId:{instanceId} sectionId:{sectionId} chartId:{chartId} status:{status} detail:{detail}", report.Id, reportInstance?.Id, section.Id, chart.Id, (int?)ex.StatusCode, ex.Detail);
                        body = ChartImageSlot.ReplaceWithNotice(body, uid, out var outsideImageElements);
                        if (outsideImageElements > 0)
                            this.Logger.LogWarning("Chart placeholder is not in an image element, a transparent image is shown in its place, reportId:{reportId} instanceId:{instanceId} sectionId:{sectionId} chartId:{chartId} occurrences:{occurrences}", report.Id, reportInstance?.Id, section.Id, chart.Id, outsideImageElements);
                        ReportSizeLimit.Validate(body.Length);
                        return;
                    }
                    this.Logger.LogDebug("Chart generated, reportId:{reportId} instanceId:{instanceId} sectionId:{sectionId} chartId:{chartId}", report.Id, reportInstance?.Id, section.Id, chart.Id);

                    // Replace Chart Stubs with the generated image.
                    body = ReportSizeLimit.Replace(body, uid, base64Image);
                });
            });
        }

        return body.RemoveInvalidUtf8Characters().RemoveInvalidUnicodeCharacters();
    }

    /// <summary>
    /// Generate the image section so that they can display image files.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="sectionContent"></param>
    /// <param name="pathToFiles"></param>
    /// <returns></returns>
    private async Task GenerateReportImageSectionsAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        Dictionary<string, ReportSectionModel> sectionContent,
        string? pathToFiles = null)
    {
        if (!String.IsNullOrWhiteSpace(pathToFiles))
        {
            var currentDate = DateTime.UtcNow;
            // For each section that is an image from 3rd party, fetch the image and cache it.
            await report.Sections
                .Where(section => section.SectionType == Entities.ReportSectionType.Image && section.IsEnabled && section.Settings.CacheData == true)
                .ForEachAsync(async section =>
            {
                var sectionData = sectionContent[section.Name];
                var settings = section.Settings;
                var url = !String.IsNullOrWhiteSpace(settings.Url) ? new Uri(settings.Url) : null;
                if (url != null)
                {
                    var response = await this.HttpClient.GetAsync(url);
                    if (response.IsSuccessStatusCode)
                    {
                        // Get the Content-Type header (e.g., "image/jpeg", "image/png")
                        var contentType = response.Content.Headers.ContentType?.MediaType;
                        var fileExtension = GetFileExtension(contentType) ?? ".bin";
                        using (Stream imageStream = await response.Content.ReadAsStreamAsync())
                        {
                            byte[] imageBytes;
                            using (var memoryStream = new MemoryStream())
                            {
                                await imageStream.CopyToAsync(memoryStream, 81920);
                                imageBytes = memoryStream.ToArray();
                            }

                            // The image is kept under the storage folder, the path is resolved there before anything is written.
                            var pathToImage = ReportImageCachePath.For(report.Id, report.Name, sectionData.Id, currentDate, fileExtension);
                            string fullPath;
                            try
                            {
                                fullPath = StoragePath.Resolve(pathToFiles, pathToImage);
                            }
                            catch (Exception ex)
                            {
                                // The section keeps the image's own address.
                                this.Logger.LogError(ex, "Section image is not cached, its path could not be resolved under the storage folder, reportId:{reportId} sectionId:{sectionId}", report.Id, section.Id);
                                return;
                            }
                            var directory = Path.GetDirectoryName(fullPath);
                            if (!string.IsNullOrEmpty(directory))
                                Directory.CreateDirectory(directory);

                            await File.WriteAllBytesAsync(fullPath, imageBytes);

                            var urlPathToImage = WebUtility.UrlEncode(pathToImage);

                            // Update the section to include the new image.
                            sectionData.Settings.UrlCache = this.TemplateOptions.SubscriberAppUrl?.Append($"api/subscriber/contents/download?path={urlPathToImage}").AbsoluteUri;
                        }
                    }
                    else
                        this.Logger.LogError("Failed to fetch data from {url}, {status}", url, response.StatusCode);
                }
            });
        }
    }


    /// <summary>
    /// Generate the data sections in the report.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="sectionContent"></param>
    /// <returns></returns>
    private async Task GenerateReportDataSectionsAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        Dictionary<string, ReportSectionModel> sectionContent)
    {
        await report.Sections
         .Where(section => section.SectionType == Entities.ReportSectionType.Data && section.IsEnabled)
         .ForEachAsync(async section =>
     {
         var sectionData = sectionContent[section.Name];
         var settings = section.Settings;
         var url = !String.IsNullOrWhiteSpace(settings.Url) ? new Uri(settings.Url) : null;
         if (url != null)
         {
             var response = await this.HttpClient.GetAsync(url);
             if (response.IsSuccessStatusCode)
             {
                 if (settings.DataType?.Equals("json", StringComparison.InvariantCultureIgnoreCase) == true)
                 {
                     // The URL points to a JSON file.
                     try
                     {
                         var data = await response.Content.ReadAsStringAsync();
                         var json = JsonDocument.Parse(data);
                         if (json != null && !String.IsNullOrWhiteSpace(settings.DataProperty))
                         {
                             var value = json.GetElementValue<string>(settings.DataProperty);
                             sectionData.Data = value;
                         }
                         else if (json != null && !String.IsNullOrWhiteSpace(settings.DataTemplate))
                         {
                             var dataTemplateKey = $"{report.Id}-{section.Id}";
                             var dataTemplate = this.ReportEngineData.GetOrAddTemplateInMemory(dataTemplateKey, settings.DataTemplate);
                             var dataEngineModel = new ReportEngineDataModel<dynamic>(json);
                             var dataHtml = await dataTemplate.RunAsync(instance =>
                             {
                                 instance.Model = dataEngineModel;
                                 instance.Data = json;
                             });
                             sectionData.Data = dataHtml;
                         }
                         else
                             sectionData.Data = data;
                     }
                     catch (Exception ex)
                     {
                         this.Logger.LogError(ex, "Failed to parse data from {url}", url);
                         sectionData.Data = ex.GetAllMessages();
                     }
                 }
                 else if (settings.DataType?.Equals("xml", StringComparison.InvariantCultureIgnoreCase) == true)
                 {
                     // The URL points to an XML file.
                     try
                     {
                         var data = await response.Content.ReadAsStringAsync();
                         var xml = new XmlDocument();
                         xml.LoadXml(data);
                         if (xml != null && !String.IsNullOrWhiteSpace(settings.DataProperty))
                         {
                             var node = xml.SelectSingleNode(settings.DataProperty);
                             if (node != null)
                             {
                                 sectionData.Data = node.InnerText;
                             }
                         }
                         else if (xml != null && !String.IsNullOrWhiteSpace(settings.DataTemplate))
                         {
                             var dataTemplateKey = $"{report.Id}-{section.Id}";
                             var dataTemplate = this.ReportEngineData.GetOrAddTemplateInMemory(dataTemplateKey, settings.DataTemplate);
                             var dataEngineModel = new ReportEngineDataModel<dynamic>(xml);
                             var dataHtml = await dataTemplate.RunAsync(instance =>
                             {
                                 instance.Model = dataEngineModel;
                                 instance.Data = xml;
                             });
                             sectionData.Data = dataHtml;
                         }
                         else
                             sectionData.Data = data;
                     }
                     catch (Exception ex)
                     {
                         this.Logger.LogError(ex, "Failed to parse data from {url}", url);
                         sectionData.Data = ex.GetAllMessages();
                     }
                 }
                 else if (settings.DataType?.Equals("csv", StringComparison.InvariantCultureIgnoreCase) == true)
                 {
                     // The URL points to a CSV file.
                     try
                     {
                         if (response.Content.Headers.ContentType?.MediaType?.Contains("text/csv") == true)
                         {
                             var contentType = response.Content.Headers.ContentType?.ToString() ?? "unknown";
                             var contentEncoding = response.Content.Headers.ContentEncoding.FirstOrDefault() ?? "none";
                             var contentLength = response.Content.Headers.ContentLength ?? -1;
                             this.Logger.LogInformation("CSV response - Type: {Type}, Encoding: {Encoding}, Length: {Length}",
                                 contentType, contentEncoding, contentLength);

                             var readStream = await response.Content.ReadAsStreamAsync();

                             // If server sent gzip but didn't tell HttpClient to decompress → handle manually
                             if (response.Content.Headers.ContentEncoding.Contains("gzip"))
                             {
                                 this.Logger.LogInformation("Detected gzip encoding - decompressing");
                                 readStream = new GZipStream(readStream, CompressionMode.Decompress, leaveOpen: true);
                             }

                             using var reader = new StreamReader(readStream, detectEncodingFromByteOrderMarks: true);

                             var records = CsvDynamicReader.ReadRecords(reader, raw => this.Logger.LogWarning("Bad CSV row: {Raw}", raw));
                             var dataEngineModel = new ReportEngineDataModel<dynamic>(records);
                             if (!String.IsNullOrWhiteSpace(settings.DataTemplate))
                             {
                                 var dataTemplateKey = $"{report.Id}-{section.Id}";
                                 var dataTemplate = this.ReportEngineData.GetOrAddTemplateInMemory(dataTemplateKey, settings.DataTemplate);
                                 var dataHtml = await dataTemplate.RunAsync(instance =>
                                 {
                                     instance.Model = dataEngineModel;
                                     instance.Data = records;
                                 });
                                 sectionData.Data = dataHtml;
                             }
                             else
                             {
                                 sectionData.Data = JsonSerializer.Serialize(records, this.SerializerOptions);
                             }
                         }
                         else
                         {
                             var data = await response.Content.ReadAsStringAsync();
                             sectionData.Data = data;
                             this.Logger.LogWarning("Non-CSV content type received: {Type}", response.Content.Headers.ContentType?.MediaType);
                         }
                     }
                     catch (Exception ex)
                     {
                         this.Logger.LogError(ex, "Failed to parse CSV from {Url}. Headers: {Headers}",
                            url,
                            string.Join(", ", response?.Content?.Headers?.Select(h => $"{h.Key}:{string.Join(",", h.Value)}") ?? []));
                         sectionData.Data = ex.GetAllMessages();
                     }
                 }
                 else
                 {
                     var data = await response.Content.ReadAsStringAsync();
                     sectionData.Data = data;
                 }
             }
             else
                 this.Logger.LogError("Failed to fetch data from {url}, {status}", url, response.StatusCode);
         }
     });
    }

    /// <summary>
    /// Strip inline base64 images out of 'html'.
    /// An article body can carry an image as a data URI, which is megabytes of characters the
    /// model cannot see and which crowds out the text it is being asked to summarize - and can
    /// push the request past the deployment's context limit on its own.
    /// </summary>
    /// <param name="html"></param>
    /// <returns>The html without any inline base64 image data.</returns>
    public static string? RemoveBase64Images(string? html)
    {
        if (String.IsNullOrEmpty(html)) return html;

        var result = Base64ImageTagRegex().Replace(html, "");
        return Base64DataUriRegex().Replace(result, "");
    }

    /// <summary>
    /// The anchor the report template gives the first rendering of a story - 'item-' followed by
    /// the content id (see the report template's story loop, which also anchors every rendering as
    /// 'item-{section id}-{content id}' so the table of contents reaches the copy in its own
    /// section). An AI section links into the report body with it, so the two have to agree.
    /// </summary>
    internal const string ContentAnchorPrefix = "item-";

    /// <summary>
    /// The prefix of a section heading's anchor in the rendered report (the template renders
    /// &lt;a id="section-{id}"&gt; and the table of contents links to it).
    /// </summary>
    internal const string SectionAnchorPrefix = "section-";

    /// <summary>
    /// Why an agent-backed section cannot be tested or discussed.
    /// </summary>
    public const string AgentNotSupportedMessage = "This AI model is agent-backed and receives only its prompts; test runs and prompt chat need a deployment-based model.";

    /// <summary>
    /// Whether the report body renders 'content' as a story in 'section', which is what carries the
    /// anchor. Mirrors the report template's story loop: a section showing only headlines links out
    /// to the story rather than anchoring it, and an image-only section renders an item only when
    /// that item has an image to show.
    /// </summary>
    /// <param name="section"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    internal static bool IsAnchoredInReport(ReportSectionModel section, TNO.TemplateEngine.Models.ContentModel content)
    {
        if (section.SectionType != Entities.ReportSectionType.Content) return false;
        if (section.Settings.ShowFullStory) return true;
        return section.Settings.ShowImage
            && (!String.IsNullOrEmpty(content.ImageContent)
                || !String.IsNullOrEmpty(content.FileReferences.FirstOrDefault()?.Path)
                || content.Body.Contains("<img"));
    }

    /// <summary>
    /// A shared client for direct-model requests. Its timeout applies to each attempt.
    /// </summary>
    private static HttpClient? _llmHttpClient;

    /// <summary>
    /// The output of an AI section a preview is waiting for.
    /// </summary>
    public const string AISectionPendingMessage = "<p><em>This AI section is being generated. The preview will update when it is ready.</em></p>";

    /// <summary>
    /// Generate and store the report's missing AI sections, without the rest of the report. A section
    /// another generator holds is left to it.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="reportInstanceId"></param>
    /// <param name="sectionContent"></param>
    /// <param name="getPreviousReportsAsync"></param>
    /// <param name="getLLMAsync"></param>
    /// <param name="cancellationToken"></param>
    /// <param name="viewContentUrlOverride">Link settings supplied by the requesting preview.</param>
    /// <returns></returns>
    public Task PrepareReportAISectionsAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        long? reportInstanceId,
        Dictionary<string, ReportSectionModel> sectionContent,
        Func<int, int?, int?, int, Task<IEnumerable<PreviousReportModel>>> getPreviousReportsAsync,
        Func<int, Task<API.Areas.Services.Models.LLM.LLMModel?>> getLLMAsync,
        CancellationToken cancellationToken = default,
        string? viewContentUrlOverride = null)
    {
        return GenerateReportAISectionsAsync(report, reportInstanceId, sectionContent, getPreviousReportsAsync, getLLMAsync, AISectionWait.Prepare, cancellationToken, viewContentUrlOverride);
    }

    /// <summary>
    /// Attach analysis evidence to content whose document did not carry it. Reports never wait for
    /// analysis: content without evidence is synthesized from its text.
    /// </summary>
    /// <param name="contents"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    private async Task AddEvidenceAsync(IEnumerable<ContentModel> contents, CancellationToken cancellationToken)
    {
        var missing = contents.Where(c => c.Evidence == null).ToArray();
        if (missing.Length == 0) return;
        try
        {
            var evidence = await this.EvidenceProvider.FindAsync(missing.Select(c => c.Id).Distinct().ToArray(), cancellationToken);
            foreach (var content in missing)
                if (evidence.TryGetValue(content.Id, out var found) && found.IsApproved) content.Evidence = found;
        }
        catch (Exception ex)
        {
            // Evidence improves the input; its absence never stops a report.
            this.Logger.LogWarning(ex, "Failed to find analysis evidence for report synthesis");
        }
    }

    /// <summary>
    /// Generate the AI sections of the report.
    /// Agent-backed sections send only their prompts, as before. Direct-model sections use bounded
    /// synthesis over every story in their scope, and reuse the stored result of an unchanged manifest.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="reportInstanceId"></param>
    /// <param name="sectionContent"></param>
    /// <param name="getPreviousReportsAsync"></param>
    /// <param name="getLLMAsync"></param>
    /// <param name="aiWait">Whether to generate missing sections, or leave them pending.</param>
    /// <param name="cancellationToken"></param>
    /// <param name="viewContentUrlOverride">Link settings supplied by the requesting preview.</param>
    /// <returns></returns>
    private async Task GenerateReportAISectionsAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        long? reportInstanceId,
        Dictionary<string, ReportSectionModel> sectionContent,
        Func<int, int?, int?, int, Task<IEnumerable<PreviousReportModel>>> getPreviousReportsAsync,
        Func<int, Task<API.Areas.Services.Models.LLM.LLMModel?>> getLLMAsync,
        AISectionWait aiWait = AISectionWait.Wait,
        CancellationToken? cancellationToken = null,
        string? viewContentUrlOverride = null)
    {
        var aiSections = report.Sections.Where(s => s.SectionType == Entities.ReportSectionType.AI && s.IsEnabled).ToArray();
        if (aiSections.Length == 0) return;

        // Previous instances are fetched once, oldest first; each section takes its own count.
        var previousReports = await GetPreviousReportsForAIAsync(report, reportInstanceId, aiSections.Max(s => s.Settings.IncludePreviousReports ?? 0), getPreviousReportsAsync);
        await AddEvidenceAsync(sectionContent, previousReports, cancellationToken ?? CancellationToken.None);
        var generator = CreateAIGenerator(this.AIResultStore);

        await aiSections.ForEachAsync(async section =>
        {
            var sectionData = sectionContent[section.Name];
            var settings = section.Settings;
            var (llm, llmError) = await ResolveSectionLlmAsync(settings, getLLMAsync);
            var projectEndpoint = llm?.ProjectEndpoint;

            if (llm == null || projectEndpoint == null)
            {
                this.Logger.LogError("LLM configuration 'ProjectEndpoint' is required.");
                sectionData.Data = llmError;
                return;
            }

            var agentName = llm.AgentName;
            if (!String.IsNullOrWhiteSpace(agentName))
            {
                // Agent-backed sections are unchanged: the agent receives only the prompts.
                var (systemPrompt, userPrompt) = AgentPrompts(settings);
                var deploymentName = llm.DeploymentName;
                if (String.IsNullOrWhiteSpace(userPrompt))
                {
                    this.Logger.LogError("Azure AI user prompt is required for report: {ReportId} and section: {SectionId}", report.Id, section.Settings.Label);
                    sectionData.Data = $"Azure AI user prompt is required";
                    return;
                }
                try
                {
                    var prompt = new StringBuilder(systemPrompt).AppendLine(userPrompt);
                    sectionData.Data = await this.AIAgentService.AnalyzeAsync(
                        agentName: agentName,
                        projectEndpoint: projectEndpoint,
                        prompt: prompt.ToString(),
                        deploymentName: deploymentName,
                        cancellationToken: cancellationToken ?? CancellationToken.None);
                }
                catch (InvalidOperationException ex)
                {
                    this.Logger.LogError(ex, "Azure AI agent configuration error for report: {ReportId} and section: {SectionId}", report.Id, section.Settings.Label);
                    sectionData.Data = ex.Message;
                }
                return;
            }

            var sectionPrevious = previousReports.TakeLast(Math.Max(0, settings.IncludePreviousReports ?? 0)).ToArray();
            var (output, error, status, claimExpiresOn) = await generator.GenerateAsync(report, reportInstanceId, section, sectionContent, sectionPrevious, llm, aiWait, cancellationToken ?? CancellationToken.None, viewContentUrlOverride);
            sectionData.AIStatus = status;
            sectionData.AIError = error;
            sectionData.AIExpiresOn = claimExpiresOn;
            if (status == AISectionStatus.Ready)
            {
                sectionData.Data = output;
                return;
            }
            if (status == AISectionStatus.NotStarted || status == AISectionStatus.Generating)
            {
                if (aiWait == AISectionWait.Wait)
                    throw new InvalidOperationException($"AI section '{section.Name}' has not finished generating. The report cannot be sent yet.");
                sectionData.Data = AISectionPendingMessage;
                return;
            }

            // A completed failure is allowed in a sent report; this setting controls its display.
            this.Logger.LogError("Failed to generate AI section. Report:{ReportId} '{ReportName}', section:{SectionId} '{SectionName}', LLM:{LLMId} '{LLMName}': {Error}",
                report.Id, report.Name, section.Id, section.Name, llm.Id, llm.Name, error);
            sectionData.Data = settings.ShowErrorDetails ? $"AI section failed: {error}" : "";
        });
    }

    /// <summary>
    /// Run one AI section once with the settings it carries (which may be unsaved drafts), recording
    /// every request and response. Nothing is read from or written to the result store, and no other
    /// section is touched.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="reportInstanceId"></param>
    /// <param name="section">The AI section; its settings are used as given.</param>
    /// <param name="sectionContent">Every section of the report with its content.</param>
    /// <param name="getPreviousReportsAsync"></param>
    /// <param name="getLLMAsync"></param>
    /// <param name="viewContentUrlOverride">Link settings supplied by the requesting preview.</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportAIResult.ReportAISectionTestResultModel> TestReportAISectionAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        long reportInstanceId,
        API.Areas.Services.Models.Report.ReportSectionModel section,
        Dictionary<string, ReportSectionModel> sectionContent,
        Func<int, int?, int?, int, Task<IEnumerable<PreviousReportModel>>> getPreviousReportsAsync,
        Func<int, Task<API.Areas.Services.Models.LLM.LLMModel?>> getLLMAsync,
        string? viewContentUrlOverride = null,
        CancellationToken cancellationToken = default)
    {
        var result = new API.Areas.Services.Models.ReportAIResult.ReportAISectionTestResultModel()
        {
            ReportId = report.Id,
            ReportInstanceId = reportInstanceId,
            SectionId = section.Id,
            Status = API.Areas.Services.Models.ReportAIResult.ReportAISectionTestStatus.Failed,
        };
        var (llm, llmError) = await ResolveSectionLlmAsync(section.Settings, getLLMAsync);
        if (llm == null)
        {
            result.Error = llmError;
            result.CompletedOn = DateTime.UtcNow;
            return result;
        }
        if (!String.IsNullOrWhiteSpace(llm.AgentName))
        {
            result.Error = AgentNotSupportedMessage;
            result.CompletedOn = DateTime.UtcNow;
            return result;
        }

        var previousReports = await GetPreviousReportsForAIAsync(report, reportInstanceId, section.Settings.IncludePreviousReports ?? 0, getPreviousReportsAsync);
        await AddEvidenceAsync(sectionContent, previousReports, cancellationToken);
        var outcome = await CreateAIGenerator(new NoReportAIResultStore())
            .TestAsync(report, section, sectionContent, previousReports, llm, viewContentUrlOverride, cancellationToken);

        result.Status = outcome.IsSuccess
            ? API.Areas.Services.Models.ReportAIResult.ReportAISectionTestStatus.Completed
            : API.Areas.Services.Models.ReportAIResult.ReportAISectionTestStatus.Failed;
        result.Output = outcome.Output;
        result.Error = outcome.Error;
        result.RequestCount = outcome.Usage?.Requests ?? 0;
        result.PromptTokens = outcome.Usage?.PromptTokens ?? 0;
        result.CompletionTokens = outcome.Usage?.CompletionTokens ?? 0;
        result.DurationMs = outcome.Usage?.DurationMs ?? 0;
        result.StoryCount = outcome.Usage?.StoriesProcessed ?? 0;
        result.ReductionDepth = outcome.Usage?.ReductionDepth ?? 0;
        result.Transcript = outcome.Transcript?.Select(ReportAISectionGenerator.ToModel).ToArray() ?? Array.Empty<API.Areas.Services.Models.ReportAIResult.LlmExchangeModel>();
        result.CompletedOn = DateTime.UtcNow;
        return result;
    }

    /// <summary>
    /// Describe the requests one AI section would send for the report's content, without sending
    /// any. An agent-backed section sends only its prompts, so that is all it describes.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="reportInstanceId"></param>
    /// <param name="section">The AI section; its settings are used as given.</param>
    /// <param name="sectionContent">Every section of the report with its content.</param>
    /// <param name="getPreviousReportsAsync"></param>
    /// <param name="getLLMAsync"></param>
    /// <param name="viewContentUrlOverride">Link settings supplied by the requesting preview.</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportAIResult.ReportAISectionPromptModel> DescribeReportAISectionAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        long? reportInstanceId,
        API.Areas.Services.Models.Report.ReportSectionModel section,
        Dictionary<string, ReportSectionModel> sectionContent,
        Func<int, int?, int?, int, Task<IEnumerable<PreviousReportModel>>> getPreviousReportsAsync,
        Func<int, Task<API.Areas.Services.Models.LLM.LLMModel?>> getLLMAsync,
        string? viewContentUrlOverride = null,
        CancellationToken cancellationToken = default)
    {
        var model = new API.Areas.Services.Models.ReportAIResult.ReportAISectionPromptModel()
        {
            ReportId = report.Id,
            ReportInstanceId = reportInstanceId,
            SectionId = section.Id,
            SectionLabel = section.Settings.Label,
            IsPlanned = true,
        };
        var (llm, llmError) = await ResolveSectionLlmAsync(section.Settings, getLLMAsync);
        if (llm == null)
        {
            model.Error = llmError;
            return model;
        }
        model.LlmName = llm.Name;

        if (!String.IsNullOrWhiteSpace(llm.AgentName))
        {
            // The agent receives one prompt: the system prompt followed by the user prompt.
            var (systemPrompt, userPrompt) = AgentPrompts(section.Settings);
            var prompt = new StringBuilder(systemPrompt).AppendLine(userPrompt).ToString();
            model.Exchanges = new[]
            {
                ReportAISectionGenerator.ToModel(new TNO.AI.Synthesis.LlmExchange("Agent request", TNO.AI.Synthesis.LlmExchangeKind.Agent, 1,
                    new[] { new TNO.AI.Synthesis.LlmMessage("user", prompt) }, null, null, null, 0, false, false, null, 0)),
            };
            return model;
        }

        var previousReports = await GetPreviousReportsForAIAsync(report, reportInstanceId, section.Settings.IncludePreviousReports ?? 0, getPreviousReportsAsync);
        await AddEvidenceAsync(sectionContent, previousReports, cancellationToken);
        var (plan, error) = CreateAIGenerator(new NoReportAIResultStore())
            .Describe(report, section, sectionContent, previousReports, llm, viewContentUrlOverride);
        model.Exchanges = plan?.Select(ReportAISectionGenerator.ToModel).ToArray() ?? Array.Empty<API.Areas.Services.Models.ReportAIResult.LlmExchangeModel>();
        model.Error = error;
        return model;
    }

    /// <summary>
    /// The previous instances AI sections read, oldest first, limited to those with content.
    /// </summary>
    private static async Task<PreviousReportModel[]> GetPreviousReportsForAIAsync(
        API.Areas.Services.Models.Report.ReportModel report,
        long? reportInstanceId,
        int previousQty,
        Func<int, int?, int?, int, Task<IEnumerable<PreviousReportModel>>> getPreviousReportsAsync)
    {
        if (previousQty <= 0) return Array.Empty<PreviousReportModel>();
        return (await getPreviousReportsAsync(report.Id, checked((int?)reportInstanceId), report.OwnerId, previousQty) ?? Array.Empty<PreviousReportModel>())
            .Where(p => p.Sections.Any(section => section.Value.Content.Any()))
            .OrderBy(p => p.PublishedOn ?? DateTime.MinValue)
            .ToArray();
    }

    /// <summary>
    /// Attach analysis evidence to the current and previous content.
    /// </summary>
    private Task AddEvidenceAsync(Dictionary<string, ReportSectionModel> sectionContent, IEnumerable<PreviousReportModel> previousReports, CancellationToken cancellationToken)
        => AddEvidenceAsync(sectionContent.Values.SelectMany(s => s.Content)
            .Concat(previousReports.SelectMany(p => p.Sections.Values.SelectMany(s => s.Content))), cancellationToken);

    /// <summary>
    /// A generator over the shared direct-model client and the specified result store.
    /// </summary>
    private ReportAISectionGenerator CreateAIGenerator(IReportAIResultStore store)
    {
        _llmHttpClient ??= new HttpClient() { Timeout = TimeSpan.FromSeconds(Math.Max(30, this.TemplateOptions.Synthesis.RequestTimeoutSeconds)) };
        return new ReportAISectionGenerator(store, new TNO.AI.LlmDirectClient(_llmHttpClient, this.Logger), this.TemplateOptions, this.Logger);
    }

    /// <summary>
    /// The section's LLM with the configured defaults applied for a missing API key or deployment
    /// name, or why it cannot be used.
    /// </summary>
    private async Task<(API.Areas.Services.Models.LLM.LLMModel? Llm, string? Error)> ResolveSectionLlmAsync(
        API.Models.Settings.ReportSectionSettingsModel settings,
        Func<int, Task<API.Areas.Services.Models.LLM.LLMModel?>> getLLMAsync)
    {
        var llm = settings.LLMId.HasValue ? await getLLMAsync(settings.LLMId.Value) : null;
        if (llm == null) return (null, "Choose an AI model for this section.");
        if (llm.ProjectEndpoint == null) return (null, "OpenAI API project endpoint is required.");
        if (String.IsNullOrWhiteSpace(llm.ApiKey) && !String.IsNullOrWhiteSpace(this.AzureOptions.AI?.ApiKey))
            llm.ApiKey = this.AzureOptions.AI.ApiKey;
        if (String.IsNullOrWhiteSpace(llm.DeploymentName) && !String.IsNullOrWhiteSpace(this.AzureOptions.AI?.DefaultModelDeploymentName))
            llm.DeploymentName = this.AzureOptions.AI.DefaultModelDeploymentName;
        return (llm, null);
    }

    /// <summary>
    /// The prompts an agent-backed section sends, with the configured defaults for missing ones.
    /// </summary>
    private (string? SystemPrompt, string? UserPrompt) AgentPrompts(API.Models.Settings.ReportSectionSettingsModel settings)
        => (!String.IsNullOrWhiteSpace(settings.SystemPrompt) ? settings.SystemPrompt : this.AzureOptions.AI?.DefaultSystemPrompt,
            !String.IsNullOrWhiteSpace(settings.UserPrompt) ? settings.UserPrompt : this.AzureOptions.AI?.DefaultUserPrompt);

    /// <summary>
    /// Each chart template has its own default settings.
    /// A section can override those setting options.
    /// </summary>
    /// <param name="chartTemplateSettings"></param>
    /// <param name="sectionSettings"></param>
    /// <returns></returns>
    private JsonDocument MergeChartOptions(API.Models.Settings.ChartTemplateSettingsModel chartTemplateSettings, API.Models.Settings.ChartSectionSettingsModel sectionSettings)
    {
        var defaultJsonText = chartTemplateSettings.Options.ToJson();
        var defaultJson = JsonNode.Parse(defaultJsonText)?.AsObject();
        if (defaultJson == null || defaultJsonText == "{}") return sectionSettings.Options;

        var sectionJsonText = sectionSettings.Options.ToJson();
        var sectionJson = JsonNode.Parse(sectionJsonText)?.AsObject();
        if (sectionJson == null || sectionJsonText == "{}") return chartTemplateSettings.Options;

        try
        {
            if (sectionJson.TryGetPropertyValue("indexAxis", out JsonNode? sectionIndexAxis))
            {
                defaultJson.Remove("indexAxis");
                defaultJson.Add("indexAxis", sectionIndexAxis.CopyNode());
            }

            if (sectionJson.TryGetPropertyValue("maintainAspectRatio", out JsonNode? sectionMaintainAspectRatio))
            {
                defaultJson.Remove("maintainAspectRatio");
                defaultJson.Add("maintainAspectRatio", sectionMaintainAspectRatio.CopyNode());
            }

            if (sectionJson.TryGetPropertyValue("aspectRatio", out JsonNode? sectionAspectRatio))
            {
                defaultJson.Remove("aspectRatio");
                defaultJson.Add("aspectRatio", sectionAspectRatio.CopyNode());
            }

            if (sectionJson.TryGetPropertyValue("scales", out JsonNode? sectionScales))
            {
                defaultJson.Remove("scales");
                defaultJson.Add("scales", sectionScales.CopyNode());
            }

            if (sectionJson.TryGetPropertyValue("plugins", out JsonNode? sectionPlugins))
            {
                var plugins = ReportExtensions.MergeChartPlugins(defaultJson["plugins"], sectionPlugins);
                defaultJson.Remove("plugins");
                defaultJson.Add("plugins", plugins);
            }

            return JsonDocument.Parse(defaultJson.ToJsonString());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to modify chart options");
        }

        return chartTemplateSettings.Options;
    }
    #endregion

    #region AV Overview
    /// <summary>
    /// Generate the output of the report with the Razor engine.
    /// </summary>
    /// <param name="reportTemplate"></param>
    /// <param name="eveningOverview"></param>
    /// <param name="isPreview"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<string> GenerateReportSubjectAsync(
        API.Areas.Services.Models.AVOverview.ReportTemplateModel reportTemplate,
        AVOverviewInstanceModel eveningOverview,
        bool isPreview = false)
    {
        var key = (isPreview ? "PREVIEW" : "FINAL") + $"-report-template-{reportTemplate.Id}-subject";
        var template = this.ReportEngineAVOverview.GetOrAddTemplateInMemory(key, reportTemplate.Subject)
            ?? throw new InvalidOperationException("Template does not exist");

        var model = new ReportEngineAVOverviewModel(eveningOverview, eveningOverview.Settings);
        return await template.RunAsync(instance =>
        {
            instance.Model = model;
            instance.Settings = model.Settings;
            instance.Content = model.Content;
            instance.Instance = model.Instance;

            instance.SubscriberAppUrl = this.TemplateOptions.SubscriberAppUrl;
            instance.ViewContentUrl = this.TemplateOptions.ViewContentUrl;
            instance.RequestTranscriptUrl = this.TemplateOptions.RequestTranscriptUrl;
            instance.AddToReportUrl = this.TemplateOptions.AddToReportUrl;
        });
    }

    /// <summary>
    /// Generate the output of the report with the Razor engine.
    /// </summary>
    /// <param name="reportTemplate"></param>
    /// <param name="eveningOverview"></param>
    /// <param name="isPreview"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<string> GenerateReportBodyAsync(
        API.Areas.Services.Models.AVOverview.ReportTemplateModel reportTemplate,
        AVOverviewInstanceModel eveningOverview,
        bool isPreview = false)
    {
        var key = (isPreview ? "PREVIEW" : "FINAL") + $"-report-template-{reportTemplate.Id}-body";
        var template = this.ReportEngineAVOverview.AddOrUpdateTemplateInMemory(key, reportTemplate.Body)
            ?? throw new InvalidOperationException("Template does not exist");

        var model = new ReportEngineAVOverviewModel(eveningOverview, eveningOverview.Settings);
        return await template.RunAsync(instance =>
        {
            instance.Model = model;
            instance.Settings = model.Settings;
            instance.Content = model.Content;
            instance.Instance = model.Instance;

            instance.SubscriberAppUrl = this.TemplateOptions.SubscriberAppUrl;
            instance.ViewContentUrl = this.TemplateOptions.ViewContentUrl;
            instance.RequestTranscriptUrl = this.TemplateOptions.RequestTranscriptUrl;
            instance.AddToReportUrl = this.TemplateOptions.AddToReportUrl;
        });
    }
    #endregion
    #endregion
}
