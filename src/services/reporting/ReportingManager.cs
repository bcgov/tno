using System.Security.Claims;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Ches.Models;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.Elastic.Models;
using TNO.Entities;
using TNO.Kafka;
using TNO.API.Areas.Services.Models.ReportAIResult;
using TNO.Kafka.Models;
using TNO.Services.Managers;
using TNO.Services.Reporting.Config;
using TNO.Services.Reporting.Models;
using TNO.TemplateEngine;
using TNO.TemplateEngine.Config;
using TNO.TemplateEngine.Converters;
using TNO.TemplateEngine.Models;
using TNO.TemplateEngine.Models.Reports;

namespace TNO.Services.Reporting;

/// <summary>
/// ReportingManager class, provides a Kafka Consumer service which imports audio from all active topics.
/// </summary>
public class ReportingManager : ServiceManager<ReportingOptions>, IServiceHealth
{
    #region Variables
    private CancellationTokenSource? _cancelToken;
    private Task? _consumer;
    private readonly TaskStatus[] _notRunning = new TaskStatus[] { TaskStatus.Canceled, TaskStatus.Faulted, TaskStatus.RanToCompletion };
    private int _retries = 0;
    private readonly JsonSerializerOptions _serializationOptions;
    private readonly ClaimsPrincipal _user;
    private readonly ReportProcessingWatchdog _watchdog;
    private readonly string? _subscriberAppUrl;
    static readonly ReportDistributionFormat[] LinkOnlyFormats = new[] { ReportDistributionFormat.LinkOnly, ReportDistributionFormat.ReceiveBoth };
    static readonly ReportDistributionFormat[] FullTextFormats = new[] { ReportDistributionFormat.FullText, ReportDistributionFormat.ReceiveBoth };
    static readonly ReportStatus[] _successfulEmailStatuses = new[] { ReportStatus.Accepted, ReportStatus.Completed };
    #endregion

    #region Properties
    /// <summary>
    /// get - Kafka Consumer.
    /// </summary>
    protected IKafkaListener<string, ReportRequestModel> Listener { get; }

    /// <summary>
    /// get - Razor report template engine.
    /// </summary>
    protected IReportEngine ReportEngine { get; }

    /// <summary>
    /// get - A latched processing failure that requires this worker to be replaced.
    /// </summary>
    public string? HealthFailureReason => _watchdog.Check(
        this.State.Status == ServiceStatus.Running && !String.IsNullOrWhiteSpace(this.Options.Topics),
        this.Listener.IsPaused,
        _consumer?.IsCompleted == true);
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a ReportingManager object, initializes with specified parameters.
    /// </summary>
    /// <param name="listener"></param>
    /// <param name="api"></param>
    /// <param name="user"></param>
    /// <param name="reportEngine"></param>
    /// <param name="chesService"></param>
    /// <param name="chesOptions"></param>
    /// <param name="serializationOptions"></param>
    /// <param name="reportOptions"></param>
    /// <param name="logger"></param>
    /// <param name="timeProvider">Optional monotonic clock for processing deadlines.</param>
    /// <param name="templateOptions">The template options, which hold the subscriber app URL the report links are built from.</param>
    public ReportingManager(
        IKafkaListener<string, ReportRequestModel> listener,
        IApiService api,
        ClaimsPrincipal user,
        IReportEngine reportEngine,
        IChesService chesService,
        IOptions<ChesOptions> chesOptions,
        IOptions<JsonSerializerOptions> serializationOptions,
        IOptions<ReportingOptions> reportOptions,
        ILogger<ReportingManager> logger,
        TimeProvider? timeProvider = null,
        IOptions<TemplateOptions>? templateOptions = null)
        : base(api, chesService, chesOptions, reportOptions, logger)
    {
        _user = user;
        _subscriberAppUrl = templateOptions?.Value.SubscriberAppUrl?.ToString();
        _watchdog = new ReportProcessingWatchdog(reportOptions.Value, timeProvider);
        this.ReportEngine = reportEngine;
        _serializationOptions = serializationOptions.Value;
        this.Listener = listener;
        this.Listener.IsLongRunningJob = true;
        this.Listener.OnError += ListenerErrorHandler;
        this.Listener.OnStop += ListenerStopHandler;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Listen to active topics and import content.
    /// </summary>
    /// <returns></returns>
    public override async Task RunAsync()
    {
        var delay = this.Options.DefaultDelayMS;

        // Always keep looping until an unexpected failure occurs.
        while (true)
        {
            var failure = this.HealthFailureReason;
            if (failure != null)
            {
                // Fail closed: do not resume or commit later offsets after a processing failure.
                // Health remains failed even if the runner retries this singleton manager.
                // OpenShift's liveness probe replaces the process with a fresh consumer.
                this.Logger.LogCritical("Reporting worker requires restart: {reason}", failure);
                _cancelToken?.Cancel();
                throw new InvalidOperationException(failure);
            }
            if (this.State.Status == ServiceStatus.RequestSleep || this.State.Status == ServiceStatus.RequestPause || this.State.Status == ServiceStatus.RequestFailed)
            {
                // An API request or failures have requested the service to stop.
                this.Logger.LogInformation("The service is stopping: '{Status}'", this.State.Status);
                this.State.Stop();

                // The service is stopping or has stopped, consume should stop too.
                this.Listener.Stop();
                _cancelToken?.Cancel();
            }
            else if (this.State.Status == ServiceStatus.Failed)
            {
                this.Logger.LogInformation("The service has failed: '{Status}'", this.State.Status);
                if (this.Options.AutoRestartAfterCriticalFailure)
                {
                    await Task.Delay(this.Options.RetryAfterCriticalFailureDelayMS);
                    this.State.Resume();
                    this.Listener.Resume();
                }
            }
            else if (this.State.Status != ServiceStatus.Running)
            {
                this.Logger.LogInformation("The service is not running: '{Status}'", this.State.Status);
            }

            if (this.State.Status == ServiceStatus.Running)
            {
                try
                {
                    var topics = this.Options.Topics.Split(',', StringSplitOptions.RemoveEmptyEntries);

                    if (topics.Length != 0)
                    {
                        this.Listener.Subscribe(topics);
                        ConsumeMessages();
                    }
                    else if (topics.Length == 0)
                    {
                        this.Listener.Stop();
                    }
                }
                catch (Exception ex)
                {
                    this.Logger.LogError(ex, "Service had an unexpected failure.");
                    this.State.RecordFailure();
                    await this.SendErrorEmailAsync("Service had an Unexpected Failure", ex);
                }
            }

            // The delay ensures we don't have a run away thread.
            this.Logger.LogTrace("Service sleeping for {delay} ms", delay);
            await Task.Delay(delay);
        }
    }

    /// <summary>
    /// Creates a new cancellation token.
    /// Create a new Task if the prior one isn't running anymore.
    /// </summary>
    private void ConsumeMessages()
    {
        if (_consumer == null || _notRunning.Contains(_consumer.Status))
        {
            // Make sure the prior task is cancelled before creating a new one.
            if (_cancelToken?.IsCancellationRequested == false)
                _cancelToken?.Cancel();
            _cancelToken = new CancellationTokenSource();
            _consumer = Task.Run(ListenerHandlerAsync, _cancelToken.Token);
        }
    }

    /// <summary>
    /// Keep consuming messages from Kafka until the service stops running.
    /// </summary>
    /// <returns></returns>
    private async Task ListenerHandlerAsync()
    {
        while (this.State.Status == ServiceStatus.Running &&
            _cancelToken?.IsCancellationRequested == false && this.HealthFailureReason == null)
        {
            await this.Listener.ConsumeAsync(HandleMessageAsync, _cancelToken.Token);
            _watchdog.PollCompleted();
        }

        // On a health failure, keep the assignment until process replacement. Unassigning here
        // could let another worker replay a report while this process still has an HTTP send in flight.
        if (this.HealthFailureReason == null) this.Listener.Stop();
    }

    /// <summary>
    /// The Kafka consumer has failed for some reason, need to record the failure.
    /// Fatal or unexpected errors will result in a request to stop consuming.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    /// <returns>True if the consumer should retry the message.</returns>
    private void ListenerErrorHandler(object sender, ErrorEventArgs e)
    {
        // Only the first retry will count as a failure.
        if (_retries == 0)
            this.State.RecordFailure();

        if (e.GetException() is KafkaException kafka && kafka.Error.IsFatal)
        {
            _watchdog.Fail($"Fatal Kafka consumer error: {kafka.Error.Code}");
            _cancelToken?.Cancel();
        }
    }

    /// <summary>
    /// The Kafka consumer has stopped which means we need to also cancel the background task associated with it.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void ListenerStopHandler(object sender, EventArgs e)
    {
        if (_consumer != null &&
            !_notRunning.Contains(_consumer.Status) &&
            _cancelToken != null && !_cancelToken.IsCancellationRequested)
        {
            _cancelToken.Cancel();
        }
    }

    /// <summary>
    /// Add the request back to the queue.
    /// </summary>
    /// <typeparam name="ET"></typeparam>
    /// <param name="message"></param>
    /// <param name="ex"></param>
    /// <returns></returns>
    private async Task AddRequestToQueue<ET>(Message<string, ReportRequestModel> message, ET? ex = null)
        where ET : Exception
    {
        // Retrying the same oversized content cannot succeed. Keep the actionable failure
        // on the instance so the owner can reduce the report before running it again.
        for (Exception? error = ex; error != null; error = error.InnerException)
            if (error is ReportTooLargeException) return;

        var failureCount = message.Value.Data.GetElementValue<int?>(".failureCount") ?? 0;
        if (this.Options.ResendOnFailure && failureCount < this.Options.ResendAttemptLimit)
        {
            message.Value.Resend = false;
            var reportingException = ex as ReportingException;
            if (reportingException != null)
            {
                message.Value.ReportInstanceId = reportingException.Error == ReportingErrors.FailedToUpdateInstance
                    ? null : reportingException.InstanceId;
            }
            // A run that saved its output is retried against that instance, whatever failed after
            // it; a failure that sends the report back to collection has no saved output to keep.
            var backToCollection = reportingException != null && !message.Value.ReportInstanceId.HasValue;
            var outputInstanceId = backToCollection ? null : GetOutputInstanceId(message.Value);
            if (outputInstanceId.HasValue) message.Value.ReportInstanceId = outputInstanceId;
            message.Value.Data = JsonSerializer.SerializeToDocument(new RetryState(reportingException?.Error, failureCount + 1, outputInstanceId), _serializationOptions);
            // Add the report request back to Kafka so that it runs again.
            await this.Api.SendMessageAsync(message.Value);
        }
    }

    /// <summary>
    /// Process one report and commit its offset only while the worker remains healthy.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    protected async Task HandleMessageAsync(ConsumeResult<string, ReportRequestModel> result)
    {
        if (this.HealthFailureReason != null) return;
        if (!_watchdog.Started(result)) return;
        var canCommit = false;
        try
        {
            var errorStatus = result.Message.Value.Data.GetElementValue<ReportingErrors?>(".error");
            if (errorStatus != null)
            {
                var failureCount = result.Message.Value.Data.GetElementValue<int?>(".failureCount") ?? 0;
                this.Logger.LogInformation("Retrying report after failure. ReportId:{reportId} InstanceId:{instanceId} FailureStatus:{status} RetryCount:{count}",
                    result.Message.Value.ReportId,
                    result.Message.Value.ReportInstanceId,
                    errorStatus,
                    failureCount);
            }
            // The service has stopped, so to should consuming messages.
            if (this.State.Status != ServiceStatus.Running)
            {
                this.Listener.Stop();
                this.State.Stop();
            }
            else
            {
                await ProcessReportAsync(result);

                // Successful run clears any errors.
                this.State.ResetFailures();
                _retries = 0;
                canCommit = true;
            }
        }
        catch (ReportingException ex)
        {
            // Failures will require retrying the report.  However, depending on the error the report instance could be in a unique state.
            // Resending a failure can result in cascading failures however, so it should limit the number of attempts.
            this.Logger.LogError("Failed to handle report. Report:'{reportName}' ReportId:{reportId} InstanceId:{instanceId} Error:{error}",
                ex.ReportName, ex.ReportId, ex.InstanceId, ex.GetDiagnosticSummary());
            await this.SendErrorEmailAsync($"Failed to handle message - {ex.Describe()}", ex, ex.Describe());
            ListenerErrorHandler(this, new ErrorEventArgs(ex));

            // Add the report request back to Kafka so that it runs again.
            await AddRequestToQueue(result.Message, ex);
            canCommit = true;
        }
        catch (HttpClientRequestException ex)
        {
            this.Logger.LogError("HTTP exception while consuming report. ReportId:{reportId} InstanceId:{instanceId} Error:{error}",
                result.Message.Value.ReportId, result.Message.Value.ReportInstanceId, ex.GetDiagnosticSummary());
            await this.SendErrorEmailAsync("HTTP exception while consuming report", ex);
            ListenerErrorHandler(this, new ErrorEventArgs(ex));

            // Add the report request back to Kafka so that it runs again.
            await AddRequestToQueue(result.Message, ex);
            canCommit = true;
        }
        catch (Exception ex)
        {
            this.Logger.LogError("Failed to handle report. ReportId:{reportId} InstanceId:{instanceId} Error:{error}",
                result.Message.Value.ReportId, result.Message.Value.ReportInstanceId, ex.GetDiagnosticSummary());
            await this.SendErrorEmailAsync("Failed to handle message", ex);
            ListenerErrorHandler(this, new ErrorEventArgs(ex));

            // Add the report request back to Kafka so that it runs again.
            await AddRequestToQueue(result.Message, ex);
            canCommit = true;
        }
        finally
        {
            // Do not acknowledge a message if recording its retry failed.
            if (!canCommit && State.Status == ServiceStatus.Running)
                _watchdog.Fail($"Report handling did not complete. ReportId:{result.Message.Value.ReportId} Offset:{result.TopicPartitionOffset}");
            try
            {
                if (canCommit && this.HealthFailureReason == null)
                {
                    _watchdog.Progress("Committing Kafka offset");
                    this.Listener.Commit(result);
                }
            }
            catch (Exception ex)
            {
                _watchdog.Fail($"Kafka commit failed. ReportId:{result.Message.Value.ReportId} InstanceId:{result.Message.Value.ReportInstanceId} Offset:{result.TopicPartitionOffset} Error:{ex.GetType().Name}");
                _cancelToken?.Cancel();
                this.Logger.LogError("Reporting commit failed; worker will restart without advancing offsets. {error}", ex.GetDiagnosticSummary());
            }
            finally
            {
                _watchdog.Completed(result.TopicPartitionOffset);
                if (this.HealthFailureReason == null && State.Status == ServiceStatus.Running)
                {
                    try
                    {
                        this.Listener.Resume();
                    }
                    catch (Exception ex)
                    {
                        _watchdog.Fail($"Kafka resume failed. Offset:{result.TopicPartitionOffset} Error:{ex.GetType().Name}");
                        _cancelToken?.Cancel();
                        this.Logger.LogError("Reporting resume failed; worker will restart. {error}", ex.GetDiagnosticSummary());
                    }
                }
            }
        }
    }

    /// <summary>
    /// Process the report request.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    private async Task ProcessReportAsync(ConsumeResult<string, ReportRequestModel> result)
    {
        var request = result.Message.Value;
        if (request.Destination.HasFlag(ReportDestination.ReportingService))
        {
            if (request.ReportType == Entities.ReportType.Content)
            {
                if (request.ReportInstanceId.HasValue)
                {
                    var instance = await this.Api.GetReportInstanceAsync(request.ReportInstanceId.Value);
                    if (instance != null && request.PrepareAISections)
                    {
                        _watchdog.Progress("Generating AI sections");
                        if (request.AISectionTest != null) await TestAISectionAsync(request, instance);
                        else await PrepareAISectionsAsync(request, instance);
                    }
                    else if (instance != null)
                    {
                        await GenerateAndSendReportAsync(request, instance);

                        if (instance.Status == ReportStatus.Failed)
                            await AddRequestToQueue<Exception>(result.Message);
                    }
                    else
                        this.Logger.LogWarning("Report instance does not exist.  Report Instance: {id}", request.ReportInstanceId);
                }
                else
                {
                    var report = await this.Api.GetReportAsync(request.ReportId);
                    if (report != null)
                    {
                        var instance = await GenerateAndSendReportAsync(request, report);

                        if (instance != null && instance.Status == ReportStatus.Failed)
                            await AddRequestToQueue<Exception>(result.Message);
                    }
                    else
                        this.Logger.LogWarning("Report does not exist.  Report: {id}", request.ReportId);
                }
            }
            else if (request.ReportType == Entities.ReportType.AVOverview)
            {
                var instance = await this.Api.GetAVOverviewInstanceAsync(request.ReportInstanceId ?? request.ReportId);
                if (instance != null)
                {
                    await GenerateAndSendReportAsync(request, instance);
                }
                else
                    this.Logger.LogWarning("AV overview instance does not exist.  Instance: {id}", request.ReportInstanceId);
            }
            else throw new NotImplementedException($"Report template type '{request.ReportType.GetName()}' has not been implemented");
        }

        // If the request originated from the scheduler service, update the last ran one.
        if (request.EventScheduleId.HasValue)
        {
            await this.Api.HandleConcurrencyAsync<API.Areas.Services.Models.EventSchedule.EventScheduleModel?>(async () =>
            {
                var eventSchedule = await this.Api.GetEventScheduleAsync(request.EventScheduleId.Value) ?? throw new NoContentException($"Event schedule {request.EventScheduleId.Value} does not exist.");
                eventSchedule.LastRanOn = DateTime.UtcNow;
                return await this.Api.UpdateEventScheduleAsync(eventSchedule, false);
            });
        }
    }

    /// <summary>
    /// Make a request to the API and get the linked report content.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="ownerId"></param>
    /// <returns></returns>
    private async Task<Dictionary<string, ReportSectionModel>> GetLinkedReportAsync(int reportId, int? ownerId)
    {
        var instance = await this.Api.GetCurrentReportInstanceAsync(reportId, ownerId);
        if (instance == null) return [];

        var sections = instance.Report?.Sections.ToDictionary(section => section.Name, section =>
        {
            var content = instance.Content.Where(c => c.SectionName == section.Name && c.Content != null).Select(c => new ContentModel(c.Content!, c.SortOrder, c.SectionName, section.Settings.Label));
            return new ReportSectionModel(section, content);
        }) ?? [];

        return sections;
    }

    /// <summary>
    /// Get the content from the previous instance of the specified 'reportId' and 'ownerId'.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="instanceId"></param>
    /// <param name="ownerId"></param>
    /// <param name="qty"></param>
    /// <returns></returns>
    public async Task<IEnumerable<PreviousReportModel>> GetPreviousReportsAsync(int reportId, int? instanceId, int? ownerId = null, int qty = 1)
    {
        var history = await this.Api.GetPreviousReportHistoryAsync(reportId, ownerId, qty, instanceId);
        return PreviousReportModel.FromHistory(history);
    }

    /// <summary>
    /// Get the LLM for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.LLM.LLMModel?> GetLLMAsync(int id)
    {
        return await this.Api.GetLLMAsync(id);
    }

    /// <summary>
    /// Fetch the current report instance content if it should be copied into the next report instance.
    /// If the next report instance
    /// </summary>
    /// <param name="request"></param>
    /// <param name="report"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task<(API.Areas.Services.Models.ReportInstance.ReportInstanceModel?, Dictionary<string, ReportSectionModel>)> PopulateReportInstance(ReportRequestModel request, API.Areas.Services.Models.Report.ReportModel report)
    {
        var sections = report.Sections.OrderBy(s => s.SortOrder).Select(s => new ReportSectionModel(s));
        var sectionContent = new Dictionary<string, ReportSectionModel>();
        API.Areas.Services.Models.Report.ReportInstanceModel? reportInstanceModel = null;

        try
        {
            reportInstanceModel = await this.Api.GetCurrentReportInstanceAsync(report.Id, request.RequestorId);
        }
        catch (Exception ex)
        {
            throw new ReportingException(report.Id, report.Name, reportInstanceModel?.Id, ReportingErrors.FailedToGetInstance, $"Failed to fetch current report instance. Report:'{report.Name}' ReportId:{report.Id}", ex);
        }

        try
        {
            // If we don't clear the prior report we must append new content to it.
            var currentSectionContent = new Dictionary<string, ReportSectionModel>();
            if (reportInstanceModel != null && !reportInstanceModel.SentOn.HasValue && !report.Settings.Content.ClearOnStartNewReport)
            {
                // Extract the section content from the current instance.
                currentSectionContent = sections.ToDictionary(s => s.Name, section =>
                {
                    section.Content = reportInstanceModel.Content.Where(ric => ric.SectionName == section.Name && ric.Content != null).Select(ric => new ContentModel(ric.Content!, ric.SortOrder, ric.SectionName));
                    return section;
                });
            }

            // Generate a new instance, or accumulate new content each time the report is run.
            var workOnCurrentInstance = reportInstanceModel != null && !(!report.Settings.Content.ClearOnStartNewReport && !report.Settings.Content.CopyPriorInstance);
            if (reportInstanceModel == null || reportInstanceModel.SentOn.HasValue || workOnCurrentInstance)
            {
                // Fetch content for every section within the report.  This will include folders and filters.
                var searchResults = await this.Api.FindContentForReportIdAsync(report.Id, workOnCurrentInstance ? reportInstanceModel?.Id : null, request.RequestorId);
                sectionContent = sections.ToDictionary(section => section.Name, section =>
                {
                    if (searchResults.TryGetValue(section.Name, out SearchResultModel<TNO.API.Areas.Services.Models.Content.ContentModel>? results))
                    {
                        var sortOrder = 0;
                        var newContent = results.Hits.Hits.Select(h => new ContentModel(h.Source, sortOrder++)).OrderBy(c => c.SortOrder).ToArray();
                        IEnumerable<ContentModel> distinctContent;
                        if (report.Settings.Content.CopyPriorInstance)
                            distinctContent = (
                            currentSectionContent.TryGetValue(section.Name, out ReportSectionModel? currentSection)
                                ? currentSection?.Content.ToArray().AppendRange(newContent).DistinctBy(c => c.Id)
                                : newContent
                            ) ?? Array.Empty<ContentModel>();
                        else
                            distinctContent = newContent;

                        section.Content = ReportEngine.OrderBySectionField(distinctContent, section.Settings.SortBy, section.Settings.SortDirection);
                        if (results.Aggregations != null)
                        {
                            section.Aggregations = new Dictionary<string, TNO.TemplateEngine.Models.Reports.AggregationRootModel>();
                            foreach (var aggregation in results.Aggregations)
                            {
                                section.Aggregations.Add(aggregation.Key, aggregation.Value.Convert());
                            }
                        }
                    }
                    return section;
                });
            }
            else
            {
                // Copy the prior report content into the new instance.
                sectionContent = currentSectionContent;
            }

            // Fetch all image data.  Need to do this in a separate step because of async+await.
            // TODO: Review this implementation due to performance issues.
            // A collection-only report is never rendered, so it never needs the images.
            foreach (var section in sectionContent.Where(_ => !report.Settings.CollectionOnly))
            {
                foreach (var content in section.Value.Content.Where(c => c.ContentType == Entities.ContentType.Image))
                {
                    content.ImageContent = await this.Api.GetImageFile(content.Id);
                }
            }

            // KGM: this logic should be removed once the underlying problem of malformed data for report content is found
            // filter out Content with no valid ContentId
            var reportInstanceContents = sectionContent.SelectMany(s => s.Value.Content.Where(c => c.Id > 0).Select(c => new ReportInstanceContent(0, c.Id, s.Key, c.SortOrder)).ToArray()).ToArray();
            var reportInstanceContentsBad = sectionContent.SelectMany(s => s.Value.Content.Where(c => c.Id == 0).Select(c => new ReportInstanceContent(0, c.Id, s.Key, c.SortOrder)).ToArray()).ToArray();
            if (reportInstanceContentsBad.Any())
            {
                this.Logger.LogWarning("Report [{name}] {generateInstance} has malformed content. It will be generated, but may not match expectations.", report.Name, request.GenerateInstance);
                foreach (var section in sectionContent)
                {
                    sectionContent[section.Key].Content = section.Value.Content.Where(c => c.Id > 0);
                }
            }
        }
        catch (Exception ex)
        {
            throw new ReportingException(report.Id, report.Name, null, ReportingErrors.FailedToGetContent, $"Failed to fetch content for report. Report:'{report.Name}' ReportId:{report.Id}", ex);
        }

        API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instanceModel = null;
        if (reportInstanceModel == null || reportInstanceModel.SentOn.HasValue)
        {
            try
            {
                // A new report instance will need to be created.
                var instanceContent = sectionContent.SelectMany(s => s.Value.Content.Select(c => new ReportInstanceContent(0, c.Id, s.Key, c.SortOrder)));
                var instance = new ReportInstance(
                    report.Id,
                    request.RequestorId,
                    instanceContent
                    )
                {
                    OwnerId = request.RequestorId ?? report.OwnerId,
                    PublishedOn = DateTime.UtcNow,
                };
                instanceModel = request.GenerateInstance ? (await this.Api.AddReportInstanceAsync(new API.Areas.Services.Models.ReportInstance.ReportInstanceModel(instance, _serializationOptions))
                    ?? throw new InvalidOperationException($"Report instance failed to be returned by API. ReportId:{report.Id}")) : null;
            }
            catch (Exception ex)
            {
                throw new ReportingException(report.Id, report.Name, instanceModel?.Id, ReportingErrors.FailedToAddInstance, $"Failed to add instance to report. Report:'{report.Name}' ReportId:{report.Id}", ex);
            }
        }
        else
        {
            try
            {
                var instanceContent = sectionContent.SelectMany(s => s.Value.Content.Select(c => new API.Areas.Services.Models.ReportInstance.ReportInstanceContentModel(reportInstanceModel.Id, c.Id, s.Key, c.SortOrder)));
                instanceModel = new API.Areas.Services.Models.ReportInstance.ReportInstanceModel((Entities.ReportInstance)reportInstanceModel, _serializationOptions)
                {
                    OwnerId = request.RequestorId ?? report.OwnerId,
                    PublishedOn = DateTime.UtcNow,
                    Content = instanceContent,
                };
                instanceModel = await SaveCollectedContentAsync(instanceModel);
            }
            catch (Exception ex)
            {
                throw new ReportingException(report.Id, report.Name, instanceModel?.Id, ReportingErrors.FailedToUpdateInstance, $"Failed to update instance for report. Report:'{report.Name}' ReportId:{report.Id}, InstanceId:{instanceModel?.Id}", ex);
            }
        }

        // The stories are in place, so the charts over them can be computed and stored with the instance.
        try
        {
            var charts = instanceModel != null
                ? await this.Api.GenerateReportInstanceChartsAsync(instanceModel.Id, request.RequestorId)
                : await this.Api.ComputeReportChartsAsync(report.Id, request.RequestorId);
            ApplyChartData(sectionContent, charts);
        }
        catch (Exception ex)
        {
            throw new ReportingException(report.Id, report.Name, instanceModel?.Id, ReportingErrors.FailedToGenerateOutput, $"Failed to generate charts for report. Report:'{report.Name}' ReportId:{report.Id}, InstanceId:{instanceModel?.Id}", ex);
        }

        return (instanceModel, sectionContent);
    }

    /// <summary>
    /// Save the stories collected into the report instance.
    /// A failed request does not say whether the API saved them, so the instance is read again.
    /// A version that has not moved means nothing was saved and the same update is sent again.
    /// A version that has moved means the update was saved, and that copy of the instance is used.
    /// An update the API rejected because the instance had changed is not sent again: the stories
    /// were collected from the copy that was replaced, so the failure goes back to collection.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel> SaveCollectedContentAsync(API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await this.Api.UpdateReportInstanceAsync(instance, true) ?? throw new InvalidOperationException($"Report instance failed to be returned by API. ReportId:{instance.ReportId}, InstanceId:{instance.Id}");
            }
            catch (Exception ex)
            {
                if (await ApiService.IsConcurrencyErrorAsync(ex)) throw;

                this.Logger.LogWarning(ex, "Failed to save the stories of a report instance; checking whether they were saved. ReportId:{reportId} InstanceId:{instanceId} Attempt:{attempt}", instance.ReportId, instance.Id, attempt);
                var latest = await this.Api.GetReportInstanceAsync(instance.Id) ?? throw new InvalidOperationException($"Report instance failed to be returned by API. ReportId:{instance.ReportId}, InstanceId:{instance.Id}");
                if (latest.Version != instance.Version)
                {
                    this.Logger.LogInformation("The stories of the report instance were saved by the failed request. ReportId:{reportId} InstanceId:{instanceId}", instance.ReportId, instance.Id);
                    return latest;
                }

                if (attempt >= this.Options.RetryLimit) throw;
                await Task.Delay(this.Options.RetryDelayMS);
            }
        }
    }

    /// <summary>
    /// Give the sections the chart data that has been computed. A chart without data renders from stories.
    /// </summary>
    /// <param name="sectionContent"></param>
    /// <param name="charts"></param>
    private static void ApplyChartData(Dictionary<string, ReportSectionModel> sectionContent, IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel> charts)
    {
        foreach (var chart in charts)
        {
            if (sectionContent.TryGetValue(chart.SectionName, out var section)) section.ChartData[chart.ChartTemplateId] = chart.Data;
        }
    }

    /// <summary>
    /// Send out an email for the specified report.
    /// Generate a report instance for this email.
    /// If an unsent report instance exists, use it instead.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="report"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    private async Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> GenerateAndSendReportAsync(ReportRequestModel request, API.Areas.Services.Models.Report.ReportModel report)
    {
        (var instanceModel, var sectionContent) = await PopulateReportInstance(request, report);
        await SendReportAsync(request, report, instanceModel, sectionContent);
        return instanceModel;
    }

    /// <summary>
    /// Determine if this request is to resend the report.
    /// A resend will result in a report being sent to all subscribers again.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="instance"></param>
    /// <returns></returns>
    private static bool IsResend(ReportRequestModel request, API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instance)
    {
        return request.Resend && !String.IsNullOrWhiteSpace(instance?.Subject) && !String.IsNullOrWhiteSpace(instance?.Body);
    }

    /// <summary>
    /// Determine if this request is a retry.
    /// A retry is due to a failure in the prior attempt.
    /// A retry will result in a report being sent only to failed subscribers.
    /// A retry reuses the instance's output. The output is saved when a run reaches the point of
    /// sending the emails, where it is known to be correct, and the request is marked then. Whatever
    /// fails after that, the retry sends the same subject and body. A request that is not marked
    /// (i.e. it failed fetching content) has to generate its output, even when the instance holds
    /// output from an earlier send.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="instance"></param>
    /// <returns></returns>
    private static bool IsRetry(ReportRequestModel request, API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instance)
    {
        return !IsResend(request, instance) && instance != null && GetOutputInstanceId(request) == instance.Id && !String.IsNullOrWhiteSpace(instance.Subject) && !String.IsNullOrWhiteSpace(instance.Body);
    }

    /// <summary>
    /// What a request that is being retried carries about the attempts before it.
    /// The names are fixed, as they are read by path whatever naming policy the service is configured with.
    /// </summary>
    /// <param name="Error">The failure of the attempt before this one.</param>
    /// <param name="FailureCount">The number of attempts that have failed.</param>
    /// <param name="OutputInstanceId">The instance an attempt saved its subject and body to.</param>
    private sealed record RetryState(
        [property: System.Text.Json.Serialization.JsonPropertyName("error")] ReportingErrors? Error,
        [property: System.Text.Json.Serialization.JsonPropertyName("failureCount")] int FailureCount,
        [property: System.Text.Json.Serialization.JsonPropertyName("outputInstanceId")] long? OutputInstanceId);

    /// <summary>
    /// Get the instance an earlier attempt of this request saved its output to.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    private static long? GetOutputInstanceId(ReportRequestModel request)
    {
        return request.Data.GetElementValue<long?>(".outputInstanceId");
    }

    /// <summary>
    /// Record on the request the instance its output was saved to, or that it has none.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="instanceId"></param>
    private void SetOutputInstanceId(ReportRequestModel request, long? instanceId)
    {
        request.Data = JsonSerializer.SerializeToDocument(new RetryState(
            request.Data.GetElementValue<ReportingErrors?>(".error"),
            request.Data.GetElementValue<int?>(".failureCount") ?? 0,
            instanceId), _serializationOptions);
    }

    /// <summary>
    /// Send out emails for the specified report instance.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="instance"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    private async Task GenerateAndSendReportAsync(ReportRequestModel request, API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance)
    {
        var resending = IsResend(request, instance);
        var retry = IsRetry(request, instance);
        var report = instance.Report ?? throw new ArgumentException("Report instance must include the report model.");
        var sections = report.Sections.OrderBy(s => s.SortOrder).Select(s => new ReportSectionModel(s));

        if (report.Settings.CollectionOnly)
        {
            await this.Api.GenerateReportInstanceChartsAsync(instance.Id, request.RequestorId);
            await SendReportAsync(request, report, instance, new());
            return;
        }

        var searchResults = !resending && !retry ? await this.Api.GetContentForReportInstanceIdAsync(instance.Id) : Array.Empty<API.Areas.Services.Models.ReportInstance.ReportInstanceContentModel>();
        var sectionContent = GetSectionContent(sections, searchResults);

        if (!resending && !retry)
        {
            // Fetch all image data.  Need to do this in a separate step because of async+await.
            // TODO: Review this implementation due to performance issues.
            // A collection-only report is never rendered, so it never needs the images.
            foreach (var section in sectionContent.Where(_ => !report.Settings.CollectionOnly))
            {
                foreach (var content in section.Value.Content.Where(c => c.ContentType == Entities.ContentType.Image))
                {
                    content.ImageContent = await this.Api.GetImageFile(content.Id);
                }
            }

            try
            {
                ApplyChartData(sectionContent, await this.Api.GetReportInstanceChartsAsync(instance.Id, request.RequestorId));
            }
            catch (Exception ex)
            {
                throw new ReportingException(report.Id, report.Name, instance.Id, ReportingErrors.FailedToGenerateOutput, $"Failed to get charts for report. Report:'{report.Name}' ReportId:{report.Id}, InstanceId:{instance.Id}", ex);
            }
        }

        await SendReportAsync(request, report, instance, sectionContent);
    }

    /// <summary>
    /// Generate and store the report instance's missing AI sections for a preview, then notify the
    /// requestor so the preview refreshes. Nothing is sent and the instance is not changed.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="instance"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    private async Task PrepareAISectionsAsync(ReportRequestModel request, API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance)
    {
        var report = instance.Report ?? throw new ArgumentException("Report instance must include the report model.");
        try
        {
            var sections = report.Sections.OrderBy(s => s.SortOrder).Select(s => new ReportSectionModel(s));
            var sectionContent = GetSectionContent(sections, await this.Api.GetContentForReportInstanceIdAsync(instance.Id));
            await this.ReportEngine.PrepareReportAISectionsAsync(report, instance.Id, sectionContent, GetPreviousReportsAsync, GetLLMAsync,
                viewContentUrlOverride: request.AIViewContentUrl);
        }
        finally
        {
            // The preview waits for this, so it is told even when preparation fails; it then shows each section's state.
            if (request.RequestorId.HasValue)
                await this.Api.NotifyReportAISectionsReadyAsync(instance.Id, request.RequestorId.Value);
        }
    }

    /// <summary>
    /// Run one AI section once with the draft settings in the request and post its output and
    /// transcript back to the API, which hands them to the requestor. Nothing is stored and the
    /// instance is not changed. A failure is posted rather than thrown: the message handler requeues
    /// a message whose handling throws, and a failing test must not run again.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="instance"></param>
    /// <returns></returns>
    private async Task TestAISectionAsync(ReportRequestModel request, API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance)
    {
        var test = request.AISectionTest!;
        var result = new ReportAISectionTestResultModel()
        {
            TestId = test.TestId,
            ReportId = instance.ReportId,
            ReportInstanceId = instance.Id,
            SectionId = test.SectionId,
            RequestorId = request.RequestorId,
            Status = ReportAISectionTestStatus.Failed,
        };
        try
        {
            var report = instance.Report ?? throw new ArgumentException("Report instance must include the report model.");
            var saved = report.Sections.FirstOrDefault(s => s.Id == test.SectionId && s.SectionType == Entities.ReportSectionType.AI)
                ?? throw new InvalidOperationException($"AI section {test.SectionId} does not exist in report {report.Id}.");

            // A copy carries the draft settings; the instance's own sections are left as they are.
            var section = new API.Areas.Services.Models.Report.ReportSectionModel()
            {
                Id = saved.Id,
                Name = saved.Name,
                Description = saved.Description,
                ReportId = saved.ReportId,
                SectionType = saved.SectionType,
                SortOrder = saved.SortOrder,
                IsEnabled = true,
                Settings = test.Settings,
            };
            var sections = report.Sections.OrderBy(s => s.SortOrder).Select(s => new ReportSectionModel(s));
            var sectionContent = GetSectionContent(sections, await this.Api.GetContentForReportInstanceIdAsync(instance.Id));
            var outcome = await this.ReportEngine.TestReportAISectionAsync(report, instance.Id, section, sectionContent, GetPreviousReportsAsync, GetLLMAsync, request.AIViewContentUrl);
            outcome.TestId = test.TestId;
            outcome.RequestorId = request.RequestorId;
            result = outcome;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to test AI section {sectionId} of report instance {instanceId}", test.SectionId, instance.Id);
            result.Error = ex.Message;
            result.CompletedOn = DateTime.UtcNow;
        }
        finally
        {
            try
            {
                await this.Api.CompleteReportAISectionTestAsync(result);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to post the outcome of AI section test {testId}", test.TestId);
            }
        }
    }

    /// <summary>
    /// Link the instance's content with its section names.
    /// </summary>
    /// <param name="sections"></param>
    /// <param name="instanceContent"></param>
    /// <returns></returns>
    private static Dictionary<string, ReportSectionModel> GetSectionContent(
        IEnumerable<ReportSectionModel> sections,
        IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceContentModel> instanceContent)
    {
        return sections.ToDictionary(s => s.Name, section =>
        {
            // Ordered as the API orders it, so a preview and a send share the AI section results.
            section.Content = instanceContent
                .Where(sr => sr.SectionName == section.Name && sr.Content != null)
                .OrderBy(ri => ri.SortOrder).ThenBy(ri => ri.ContentId)
                .Select(ri => new ContentModel(ri.Content!, ri.SortOrder)).ToArray();
            return section;
        });
    }

    /// <summary>
    /// Checks if a report has any subscribers, including those in distribution lists.
    /// </summary>
    /// <param name="report">The report model to check for subscribers.</param>
    /// <returns>True if there are any subscribers, false otherwise.</returns>
    private async Task<bool> CheckForSubscribersAsync(API.Areas.Services.Models.Report.ReportModel report)
    {
        var subscribers = report.Subscribers.Where(s => s.IsSubscribed && s.User != null && s.User.IsVacationMode() != true).ToArray();
        if (subscribers.Any())
        {
            return true;
        }

        // If there are no direct subscribers, check for distribution lists
        foreach (var subscriber in report.Subscribers)
        {
            if (subscriber.User?.AccountType == UserAccountType.Distribution)
            {
                var distributionList = await this.Api.GetDistributionListAsync(subscriber.UserId);
                if (distributionList.Any(x => !x.IsVacationMode()))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Generate the report output and send it to all subscribers.
    /// Ensure the instance is updated with the results.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="report"></param>
    /// <param name="instance"></param>
    /// <param name="sectionContent"></param>
    /// <returns></returns>
    private async Task SendReportAsync(
        ReportRequestModel request,
        API.Areas.Services.Models.Report.ReportModel report,
        API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instance,
        Dictionary<string, ReportSectionModel> sectionContent)
    {
        var hadSavedOutput = GetOutputInstanceId(request).HasValue;
        try
        {
            if (report.Settings.CollectionOnly)
            {
                // The stories and charts are saved; this report only feeds other reports, so it is
                // neither rendered nor emailed. It is not marked sent, so it keeps collecting.
                if (instance != null)
                {
                    // It has no rendered output; drop any left from before, which may exceed the size limit.
                    instance.Body = "";
                    instance.Status = ReportStatus.Completed;
                    instance.Response = JsonSerializer.SerializeToDocument(new { Message = "Collection only: content collected, report not rendered or sent." }, _serializationOptions);
                }
                this.Logger.LogInformation("Collection-only report collected without rendering or sending. ReportId:{reportId}, InstanceId:{instanceId}", report.Id, instance?.Id);
                return;
            }

            _watchdog.Progress("Rendering report");
            var (subject, linkBody, fullBody) = await GenerateReportOutputAsync(request, report, instance, sectionContent);

            if (request.SendToSubscribers || !String.IsNullOrEmpty(request.To))
            {
                var hasSubscribers = await CheckForSubscribersAsync(report);
                if (!hasSubscribers)
                {
                    if (instance != null)
                    {
                        instance.Status = ReportStatus.Cancelled;
                        instance.Response = JsonSerializer.SerializeToDocument(new { Error = "No subscribers found for this report." }, _serializationOptions);
                    }
                    this.Logger.LogWarning("No subscribers found for report. ReportId:{reportId}", report.Id);
                    return;
                }

                _watchdog.Progress("Sending report emails");
                await SendEmailsAsync(request, report, instance, subject, linkBody, fullBody);
            }

            // Only clear folders if the instance was successfully saved.
            if (instance != null &&
                report.Settings.Content.ClearFolders &&
                request.SendToSubscribers &&
                !IsResend(request, instance))
            {
                // TODO: On a failure or a resend this could result in removing content in a folder that is not part of the report (due to timing).
                await this.Api.ClearFoldersInReport(report.Id);
            }
        }
        finally
        {
            if (request.GenerateInstance && instance != null)
            {
                try
                {
                    await UpdateReportInstanceAsync(instance, false);
                }
                catch
                {
                    // Output this run generated was not saved, so a retry has nothing to reuse.
                    if (!hadSavedOutput) SetOutputInstanceId(request, null);
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// Generate the subject, and both email body messages based on the report template and content.
    /// Only regenerate the report if required.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="report"></param>
    /// <param name="instance"></param>
    /// <param name="sectionContent"></param>
    /// <returns></returns>
    /// <exception cref="ReportingException"></exception>
    private async Task<(string subject, string linkBody, string fullBody)> GenerateReportOutputAsync(
        ReportRequestModel request,
        API.Areas.Services.Models.Report.ReportModel report,
        API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instance,
        Dictionary<string, ReportSectionModel> sectionContent)
    {
        try
        {
            var resend = IsResend(request, instance);
            var retry = IsRetry(request, instance);
            if (resend || retry) TNO.Core.Reporting.ReportSizeLimit.Validate(instance!.Body.Length);
            else ReportSizeValidator.Validate(sectionContent.Values);
            var subject = resend || retry ? instance!.Subject : await this.ReportEngine.GenerateReportSubjectAsync(report, instance, sectionContent, false, false);
            // We regenerate the link only email because we don't save it.  This could be an issue if the template needed content information in it.
            var linkOnlyFormatBody = await this.ReportEngine.GenerateReportBodyAsync(
                report,
                instance,
                sectionContent,
                GetLinkedReportAsync,
                GetPreviousReportsAsync,
                GetLLMAsync,
                this.Options.ImageVolumePath,
                true,
                false);
            var fullTextFormatBody = resend || retry ? instance!.Body : await this.ReportEngine.GenerateReportBodyAsync(
                report,
                instance,
                sectionContent,
                GetLinkedReportAsync,
                GetPreviousReportsAsync,
                GetLLMAsync,
                this.Options.ImageVolumePath,
                false,
                false);

            return (subject, linkOnlyFormatBody, fullTextFormatBody);
        }
        catch (Exception ex)
        {
            if (instance != null)
            {
                instance.Status = ReportStatus.Failed;
                instance.Response = JsonSerializer.SerializeToDocument(new { Error = ex.GetAllMessages() }, _serializationOptions);
            }

            throw new ReportingException(report.Id, report.Name, instance?.Id, ReportingErrors.FailedToGenerateOutput, $"Failed to generate output for report. Report:'{report.Name}' ReportId:{report.Id}, InstanceId:{instance?.Id}", ex);
        }
    }

    /// <summary>
    /// Request a link grant for one send of the report instance.
    /// When the request fails the emails are sent without it, and their links ask the reader to sign in.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="instanceId"></param>
    /// <returns>The grant token, or null when no grant was issued.</returns>
    private async Task<string?> AddLinkGrantAsync(API.Areas.Services.Models.Report.ReportModel report, long instanceId)
    {
        try
        {
            var grant = await this.Api.AddReportLinkGrantAsync(instanceId);
            if (!String.IsNullOrWhiteSpace(grant?.Token)) return grant.Token;
            this.Logger.LogError("No link grant was issued, the report links will ask for sign-in. Report:{name} ReportId:{reportId} InstanceId:{instanceId}", report.Name, report.Id, instanceId);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to request a link grant, the report links will ask for sign-in. Report:{name} ReportId:{reportId} InstanceId:{instanceId}", report.Name, report.Id, instanceId);
        }
        return null;
    }

    /// <summary>
    /// Send report out by email to all subscribers and their configured formats (link and/or full body).
    /// </summary>
    /// <param name="request"></param>
    /// <param name="report"></param>
    /// <param name="instance"></param>
    /// <param name="subject"></param>
    /// <param name="linkBody"></param>
    /// <param name="fullBody"></param>
    /// <returns></returns>
    /// <exception cref="ReportingException"></exception>
    private async Task SendEmailsAsync(
        ReportRequestModel request,
        API.Areas.Services.Models.Report.ReportModel report,
        API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instance,
        string subject,
        string linkBody,
        string fullBody)
    {
        if (!String.IsNullOrWhiteSpace(report.Settings.From))
        {
            request.From = report.Settings.From;
        }

        // TODO: This implementation can result in one set of emails being successful and the second failing.
        var responseModel = new ReportEmailResponseModel();
        try
        {
            var userReportInstances = new List<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>();
            if (!this.Options.UseMailMerge && instance?.Id > 0)
            {
                // Get users who have either received the email, or failed.
                userReportInstances.AddRange(await this.Api.GetUserReportInstancesAsync(instance.Id));
            }

            var (linkEmails, fullEmails) = await GetEmailAddressesAsync(request, report, instance, userReportInstances);

            var sendLinkOnly = !report.Settings.DoNotSendEmail && String.IsNullOrEmpty(request.To) && (linkEmails[EmailSentTo.To].Any() || linkEmails[EmailSentTo.CC].Any() || linkEmails[EmailSentTo.BCC].Any());
            var sendFullText = !report.Settings.DoNotSendEmail && (fullEmails[EmailSentTo.To].Any() || fullEmails[EmailSentTo.CC].Any() || fullEmails[EmailSentTo.BCC].Any() || !String.IsNullOrEmpty(request.To));

            // CHES rejects an email without a subject or body.  Fail before anything is sent, or saved to the instance, so a retry generates the output again.
            if ((sendLinkOnly || sendFullText) && String.IsNullOrWhiteSpace(subject))
                throw new InvalidOperationException("The report output has no subject.");
            if (sendLinkOnly && String.IsNullOrWhiteSpace(linkBody))
                throw new InvalidOperationException("The report output has no link only body.");
            if (sendFullText && String.IsNullOrWhiteSpace(fullBody))
                throw new InvalidOperationException("The report output has no full text body.");

            if (instance != null && request.GenerateInstance)
            {
                instance.Subject = subject;
                instance.Body = fullBody;
                if (instance.PublishedOn == null) instance.PublishedOn = DateTime.UtcNow;
                if (request.SendToSubscribers)
                    instance.SentOn = DateTime.UtcNow; // We track when it was sent, even if it failed.
                // The output is correct at this point, so a retry of anything that fails from here on reuses it.
                SetOutputInstanceId(request, instance.Id);
            }

            // Each send gets its own link grant, so the links in these emails open the instance without signing in.
            // Only the emailed copies carry the grant; the body saved to the instance does not.
            if ((sendLinkOnly || sendFullText) && instance?.Id > 0 && String.IsNullOrWhiteSpace(_subscriberAppUrl))
            {
                this.Logger.LogWarning("The subscriber app URL is not configured, the emailed report links will not carry a link grant and will ask for sign-in. Report:{name} ReportId:{reportId} InstanceId:{instanceId}", report.Name, report.Id, instance.Id);
            }
            else if ((sendLinkOnly || sendFullText) && instance?.Id > 0)
            {
                var token = await AddLinkGrantAsync(report, instance.Id);
                if (token != null)
                {
                    linkBody = LinkGrantUrl.Apply(linkBody, _subscriberAppUrl, instance.Id, token);
                    fullBody = LinkGrantUrl.Apply(fullBody, _subscriberAppUrl, instance.Id, token);
                }
            }

            if (sendLinkOnly)
            {
                // Send the email.
                var (linkOnlyStatus, responseLinkOnly) = await SendEmailAsync(
                    request,
                    linkEmails[EmailSentTo.To],
                    linkEmails[EmailSentTo.CC],
                    linkEmails[EmailSentTo.BCC],
                    subject,
                    linkBody,
                    $"{report.Name}-{report.Id}-linkOnly",
                    UpdateUserReportInstances(report, instance, userReportInstances, false));
                responseModel.LinkOnlyFormatResponse = JsonSerializer.SerializeToDocument(responseLinkOnly, _serializationOptions);

                if (instance != null)
                {
                    instance.Status = linkOnlyStatus;
                    instance.Response = JsonSerializer.SerializeToDocument(responseModel, _serializationOptions);
                }
            }

            if (sendFullText)
            {
                // Send the email.
                var (fullTextStatus, responseFullText) = await SendEmailAsync(
                    request,
                    fullEmails[EmailSentTo.To],
                    fullEmails[EmailSentTo.CC],
                    fullEmails[EmailSentTo.BCC],
                    subject,
                    fullBody,
                    $"{report.Name}-{report.Id}",
                    UpdateUserReportInstances(report, instance, userReportInstances, true));
                responseModel.FullTextFormatResponse = JsonSerializer.SerializeToDocument(responseFullText, _serializationOptions);

                if (instance != null)
                {
                    instance.Status = fullTextStatus;
                    instance.Response = JsonSerializer.SerializeToDocument(responseModel, _serializationOptions);
                }
            }

            // If the report wasn't sent out due to having no subscribers, update the status based on the current status.
            if (instance != null && !linkEmails[EmailSentTo.To].Any() && !linkEmails[EmailSentTo.CC].Any() && !linkEmails[EmailSentTo.BCC].Any() &&
                !fullEmails[EmailSentTo.To].Any() && !fullEmails[EmailSentTo.CC].Any() && !fullEmails[EmailSentTo.BCC].Any())
            {
                // A report without subscribers is cancelled (it should never have gotten this far).
                // All other statuses are considered complete, as there is no more work to do.
                if (instance.Status == ReportStatus.Submitted)
                    instance.Status = ReportStatus.Cancelled;
                else
                    instance.Status = ReportStatus.Completed;
            }
            else if (instance != null && report.Settings.DoNotSendEmail)
            {
                instance.Status = ReportStatus.Cancelled;
            }
        }
        catch (ChesException ex)
        {
            this.Logger.LogError(ex, "Failed to email report.  ReportId:{reportId}, InstanceId:{instanceId}", report.Id, instance?.Id);
            if (responseModel.LinkOnlyFormatResponse != null)
                responseModel.LinkOnlyFormatResponse = JsonSerializer.SerializeToDocument(ex.Data["error"], _serializationOptions);
            else
                responseModel.FullTextFormatResponse = JsonSerializer.SerializeToDocument(ex.Data["error"], _serializationOptions);

            if (instance != null)
            {
                instance.Status = ReportStatus.Failed;
                instance.Response = JsonSerializer.SerializeToDocument(responseModel, _serializationOptions);
            }
            throw new ReportingException(report.Id, report.Name, instance?.Id, ReportingErrors.FailedToEmail, $"Failed to email report. Report:'{report.Name}' ReportId:{report.Id}, InstanceId:{instance?.Id}", ex);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to email report.  ReportId:{reportId}, InstanceId:{instanceId}", report.Id, instance?.Id);
            if (instance != null)
            {
                instance.Status = ReportStatus.Failed;
                instance.Response = JsonSerializer.SerializeToDocument(responseModel, _serializationOptions);
            }
            throw new ReportingException(report.Id, report.Name, instance?.Id, ReportingErrors.FailedToEmail, $"Failed to email report. Report:'{report.Name}' ReportId:{report.Id}, InstanceId:{instance?.Id}", ex);
        }
    }

    /// <summary>
    /// Update the specified report instance.
    /// Keep looping until successful.
    /// </summary>
    /// <param name="instance"></param>
    /// <param name="updateContent"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task UpdateReportInstanceAsync(API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance, bool updateContent)
    {
        // Do not serialize a legacy oversized body again just to record a failed send.
        TNO.Core.Reporting.ReportSizeLimit.Validate(instance.Body.Length);
        _watchdog.Progress("Saving report status");
        // Need to keep trying until successful.
        var isUpdated = false;
        var count = 0;
        while (!isUpdated)
        {
            try
            {
                // We're getting optimistic errors here, most likely due to changes occurring from the UI.  Since we only need to change values related to status, we can get the latest and reapply.
                var latestInstanceModel = await this.Api.GetReportInstanceAsync(instance.Id) ?? throw new InvalidOperationException("Report instance failed to be returned by API");
                if (latestInstanceModel.Version != instance.Version)
                {
                    latestInstanceModel.Subject = instance.Subject;
                    latestInstanceModel.Body = instance.Body;
                    latestInstanceModel.SentOn = instance.SentOn;
                    latestInstanceModel.Status = instance.Status;
                    latestInstanceModel.Response = instance.Response;
                    latestInstanceModel.PublishedOn = instance.PublishedOn;
                    if (!updateContent) latestInstanceModel.Content = [];
                    instance = await this.Api.UpdateReportInstanceAsync(latestInstanceModel, updateContent) ?? throw new InvalidOperationException("Report instance failed to be returned by API");
                }
                else
                {
                    if (!updateContent) instance.Content = [];
                    instance = await this.Api.UpdateReportInstanceAsync(instance, updateContent) ?? throw new InvalidOperationException("Report instance failed to be returned by API");
                }

                isUpdated = true;
            }
            catch (Exception ex)
            {
                count++;
                this.Logger.LogError(ex, "Failed to update report instance. ReportId:{reportId} InstanceId:{instanceId}", instance.ReportId, instance.Id);
                if (count >= this.Options.RetryConcurrencyFailureLimit)
                    throw;
            }
        }
    }

    /// <summary>
    /// Provides callback function when sending an email to save the responses.
    /// </summary>
    /// <param name="report"></param>
    /// <param name="instance"></param>
    /// <param name="fullBodyReport"></param>
    /// <returns></returns>
    private Func<IEnumerable<UserEmail>, ReportStatus, JsonDocument, Task> UpdateUserReportInstances(
        API.Areas.Services.Models.Report.ReportModel report,
        API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instance,
        List<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel> userReportInstances,
        bool fullBodyReport)
    {
        return async (IEnumerable<UserEmail> users, ReportStatus status, JsonDocument response) =>
        {
            if (instance?.Id > 0)
            {
                var updateUserReportInstances = new List<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>();
                foreach (var user in users)
                {
                    var userReportInstance = userReportInstances.FirstOrDefault(uri => uri.UserId == user.UserId);
                    if (userReportInstance == null)
                    {
                        userReportInstance = new API.Areas.Services.Models.ReportInstance.UserReportInstanceModel(user.UserId, instance.Id)
                        {
                            LinkStatus = !fullBodyReport ? status : ReportStatus.Pending,
                            LinkSentOn = !fullBodyReport ? DateTime.UtcNow : null,
                            LinkResponse = !fullBodyReport ? response : JsonDocument.Parse("{}"),
                            TextStatus = fullBodyReport ? status : ReportStatus.Pending,
                            TextSentOn = fullBodyReport ? DateTime.UtcNow : null,
                            TextResponse = fullBodyReport ? response : JsonDocument.Parse("{}"),
                        };
                        userReportInstances.Add(userReportInstance);
                    }
                    else
                    {
                        if (!fullBodyReport)
                        {
                            userReportInstance.LinkStatus = status;
                            userReportInstance.LinkSentOn = DateTime.UtcNow;
                            userReportInstance.LinkResponse = response;
                        }
                        else
                        {
                            userReportInstance.TextStatus = status;
                            userReportInstance.TextSentOn = DateTime.UtcNow;
                            userReportInstance.TextResponse = response;
                        }
                    }
                    updateUserReportInstances.Add(userReportInstance);
                }
                var toEmails = String.Join(",", users.Select(u => u.To));
                var ccEmails = String.Join(",", users.SelectMany(u => u.CC.Select(v => v.To)));
                var bccEmails = String.Join(",", users.SelectMany(u => u.BCC.Select(v => v.To)));
                this.Logger.LogDebug("Saving email responses.  reportId:{reportId}, InstanceId:{instanceId}, Status:{status}, To:{to}, CC:{cc}, BCC:{bcc}", report.Id, instance.Id, status, toEmails, ccEmails, bccEmails);
                await this.Api.AddOrUpdateUserReportInstancesAsync(updateUserReportInstances);
            }
        };
    }

    /// <summary>
    /// Update the specified report instance.
    /// Keep looping until successful.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task UpdateReportInstanceAsync(API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel instance)
    {
        // Need to keep trying until successful.
        var count = 0;
        var isUpdated = false;
        while (!isUpdated)
        {
            try
            {
                // We're getting optimistic errors here, most likely due to changes occurring from the UI.  Since we only need to change values related to status, we can get the latest and reapply.
                var latestInstanceModel = await this.Api.GetAVOverviewInstanceAsync(instance.Id) ?? throw new InvalidOperationException("Report instance failed to be returned by API");
                if (latestInstanceModel.Version != instance.Version)
                {
                    latestInstanceModel.Response = instance.Response;
                    latestInstanceModel.PublishedOn = instance.PublishedOn;
                    instance = await this.Api.UpdateAVOverviewInstanceAsync(latestInstanceModel) ?? throw new InvalidOperationException("Report instance failed to be returned by API");
                }
                else
                    instance = await this.Api.UpdateAVOverviewInstanceAsync(instance) ?? throw new InvalidOperationException("Report instance failed to be returned by API");

                isUpdated = true;
            }
            catch (Exception ex)
            {
                count++;
                this.Logger.LogError(ex, "Failed to update AV overview report instance. InstanceId:{instanceId}", instance.Id);
                if (count >= this.Options.RetryConcurrencyFailureLimit)
                    throw;
            }
        }
    }

    /// <summary>
    /// Get all the emails that both the link and full text report should be sent to.
    /// Do not include subscribers that have already received this report unless this is a resend.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="report"></param>
    /// <param name="instance"></param>
    /// <param name="userReportInstances"></param>
    /// <returns></returns>
    private async Task<(Dictionary<EmailSentTo, List<UserEmail>> link, Dictionary<EmailSentTo, List<UserEmail>> full)> GetEmailAddressesAsync(
            ReportRequestModel request,
            API.Areas.Services.Models.Report.ReportModel report,
            API.Areas.Services.Models.ReportInstance.ReportInstanceModel? instance,
            IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel> userReportInstances)
    {
        var linkOnlyFormatSubscribers = report.Subscribers.Where(s =>
            s.IsSubscribed &&
            s.User != null &&
            !s.User.IsVacationMode() &&
            LinkOnlyFormats.Contains(s.Format) &&
            (request.Resend ||
                !userReportInstances.Any(uri =>
                    uri.UserId == s.UserId &&
                    _successfulEmailStatuses.Contains(uri.LinkStatus) &&
                    (instance == null || uri.InstanceId == instance.Id)))).ToArray();
        var fullTextFormatSubscribers = report.Subscribers.Where(s =>
            s.IsSubscribed &&
            s.User != null &&
            !s.User.IsVacationMode() &&
            FullTextFormats.Contains(s.Format) &&
            (request.Resend ||
                !userReportInstances.Any(uri =>
                    uri.UserId == s.UserId &&
                    _successfulEmailStatuses.Contains(uri.TextStatus) &&
                    (instance == null || uri.InstanceId == instance.Id)))).ToArray();

        var linkEmails = await GetEmailAddressesAsync(request, linkOnlyFormatSubscribers, userReportInstances);
        var fullEmails = await GetEmailAddressesAsync(request, fullTextFormatSubscribers, userReportInstances);

        return (linkEmails, fullEmails);
    }

    /// <summary>
    /// Get all the emails for this report request.
    /// Only include users who have not received an email, or include all users if the request is to resend.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="subscribers"></param>
    /// <param name="userReportInstances"></param>
    /// <returns></returns>
    private async Task<Dictionary<EmailSentTo, List<UserEmail>>> GetEmailAddressesAsync(
        ReportRequestModel request,
        API.Areas.Services.Models.Report.UserReportModel[] subscribers,
        IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel> userReportInstances)
    {
        var emails = new Dictionary<EmailSentTo, List<UserEmail>>()
        {
            { EmailSentTo.To, new List<UserEmail>() },
            { EmailSentTo.CC, new List<UserEmail>() },
            { EmailSentTo.BCC, new List<UserEmail>() },
        };

        foreach (var user in subscribers)
        {
            if (user.User == null) throw new InvalidOperationException("Report subscriber is missing user information");

            // Only include users who have not received an email yet.
            var (a, b, c) = await GetEmailAddressesAsync(user.UserId, user.User.GetEmail(), user.User.AccountType, user.SendTo);
            emails[EmailSentTo.To].AddRange(a.Where(s => request.Resend || !userReportInstances.Any(uri => uri.UserId == s.UserId && _successfulEmailStatuses.Contains(uri.LinkStatus))));
            emails[EmailSentTo.CC].AddRange(b.Where(s => request.Resend || !userReportInstances.Any(uri => uri.UserId == s.UserId && _successfulEmailStatuses.Contains(uri.LinkStatus))));
            emails[EmailSentTo.BCC].AddRange(c.Where(s => request.Resend || !userReportInstances.Any(uri => uri.UserId == s.UserId && _successfulEmailStatuses.Contains(uri.LinkStatus))));
        }

        return emails;
    }

    /// <summary>
    /// Return a user email, or return all user email addresses in a distribution list.
    /// </summary>
    /// <param name="userId"></param>
    /// <param name="email"></param>
    /// <param name="isVacationMode"></param>
    /// <param name="accountType"></param>
    /// <param name="sendTo"></param>
    /// <returns></returns>
    private async Task<(IEnumerable<UserEmail> to, IEnumerable<UserEmail> cc, IEnumerable<UserEmail> bcc)> GetEmailAddressesAsync(int userId, string email, UserAccountType accountType, EmailSentTo sendTo)
    {
        var to = new List<UserEmail>();
        var cc = new List<UserEmail>();
        var bcc = new List<UserEmail>();
        // If the user is a distribution list, fetch the rest of the users.
        if (accountType == UserAccountType.Distribution)
        {
            var users = await this.Api.GetDistributionListAsync(userId);
            var filteredUsers = users.Where(u => !u.IsVacationMode() && u.GetEmail().IsValidEmail()).ToList();
            var emails = filteredUsers.Select(u => new UserEmail(u.Id, u.GetEmail()));
            switch (sendTo)
            {
                case EmailSentTo.To:
                    to.AddRange(emails);
                    break;
                case EmailSentTo.CC:
                    cc.AddRange(emails);
                    break;
                case EmailSentTo.BCC:
                    bcc.AddRange(emails);
                    break;
            }
        }
        else if (email.IsValidEmail())
        {
            switch (sendTo)
            {
                case EmailSentTo.To:
                    to.Add(new UserEmail(userId, email));
                    break;
                case EmailSentTo.CC:
                    cc.Add(new UserEmail(userId, email));
                    break;
                case EmailSentTo.BCC:
                    bcc.Add(new UserEmail(userId, email));
                    break;
            }
        }
        else
        {
            this.Logger.LogError("Email address is invalid {email}", email);
        }

        return (to.Distinct(), cc.Distinct(), bcc.Distinct());
    }

    /// <summary>
    /// Send out an email for the specified report.
    /// Generate a report instance for this email.
    /// Send an email merge to CHES.
    /// This will send out a separate email to each context provided.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="instance"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    private async Task GenerateAndSendReportAsync(ReportRequestModel request, API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel instance)
    {
        var model = new AVOverviewInstanceModel(instance);
        var template = instance.Template ?? throw new InvalidOperationException($"Report template was not included in model.");

        // No need to send an email if there are no subscribers.
        if (request.SendToSubscribers)
        {
            var userReportInstances = new List<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>();
            if (!this.Options.UseMailMerge && instance.Id > 0)
            {
                userReportInstances.AddRange(await this.Api.GetUserAVOverviewInstancesAsync(instance.Id));
            }

            var subscribers = instance.Subscribers.Where(s => s.IsSubscribed).ToArray();

            var to = new List<UserEmail>();
            var cc = new List<UserEmail>();
            var bcc = new List<UserEmail>();
            foreach (var user in subscribers)
            {
                // Determine which users have already received the email.
                var (a, b, c) = await GetEmailAddressesAsync(user.Id, user.GetEmail(), user.AccountType, user.SendTo);
                to.AddRange(a.Where(s => request.Resend || !userReportInstances.Any(uri => uri.UserId == s.UserId && _successfulEmailStatuses.Contains(uri.Status))));
                cc.AddRange(b.Where(s => request.Resend || !userReportInstances.Any(uri => uri.UserId == s.UserId && _successfulEmailStatuses.Contains(uri.Status))));
                bcc.AddRange(c.Where(s => request.Resend || !userReportInstances.Any(uri => uri.UserId == s.UserId && _successfulEmailStatuses.Contains(uri.Status))));
            }

            if (to.Any() || !String.IsNullOrEmpty(request.To))
            {
                var subject = await this.ReportEngine.GenerateReportSubjectAsync(template, model, false);
                var body = await this.ReportEngine.GenerateReportBodyAsync(template, model, false);

                // Send the email.
                var (status, response) = await SendEmailAsync(request, to, cc, bcc, subject, body, $"{instance.TemplateType}-{instance.Id}", async (users, status, response) =>
                {
                    if (instance.Id > 0)
                    {
                        var userReportInstances = users.Select((user) => new API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel(user.UserId, instance.Id, DateTime.UtcNow, status, response));
                        await this.Api.AddOrUpdateUserAVOverviewInstancesAsync(userReportInstances);
                    }
                });

                // Update the report instance with the email response.
                instance.Response = JsonSerializer.SerializeToDocument(response, _serializationOptions);
            }

            instance.IsPublished = true;
            await UpdateReportInstanceAsync(instance);
        }
    }

    /// <summary>
    /// Send an email to CHES.
    /// Also update user report instances to identify who has received an email.
    /// Handles sending email as a mail merge, or individually.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="to"></param>
    /// <param name="cc"></param>
    /// <param name="bcc"></param>
    /// <param name="subject"></param>
    /// <param name="body"></param>
    /// <param name="tag"></param>
    /// <returns></returns>
    private async Task<(ReportStatus status, EmailResponseModel[] response)> SendEmailAsync(
        ReportRequestModel request,
        IEnumerable<UserEmail> to,
        IEnumerable<UserEmail> cc,
        IEnumerable<UserEmail> bcc,
        string subject,
        string body,
        string tag,
        Func<IEnumerable<UserEmail>, ReportStatus, JsonDocument, Task> updateCallbackAsync)
    {
        await HandleChesEmailOverrideAsync(request.RequestorId);

        var contexts = new List<(UserEmail User, EmailContextModel Context)>();
        if (!String.IsNullOrWhiteSpace(request.To) && request.To.IsValidEmail())
        {
            // Add a context for the requested list of users.
            var toAddresses = request.To.Split(",").Select(v => v.Trim()).ToArray();
            contexts.Add((new UserEmail(0, request.To), new EmailContextModel(toAddresses, new Dictionary<string, object>(), DateTime.Now)
            {
                Tag = tag,
            }));
        }
        else
        {
            var sendToRequestorSeparately = request.RequestorId.HasValue && (cc.Any() || bcc.Any());
            var requestor = sendToRequestorSeparately ? await this.Api.GetUserAsync(request.RequestorId!.Value) : null;
            var requestorEmail = !String.IsNullOrWhiteSpace(requestor?.PreferredEmail) ? requestor.PreferredEmail : requestor?.Email;

            // Do not send multiple emails to the requestor if there is also a CC/BCC list.
            var toAddresses = String.IsNullOrWhiteSpace(requestorEmail) ? to.Distinct() : to.Distinct().Where(v => v.To != requestorEmail);
            var toContexts = toAddresses
                .Where(v => v.To.IsValidEmail())
                .Select(v => (v, new EmailContextModel(new[] { v.To }, new Dictionary<string, object>(), DateTime.Now)
                {
                    Tag = tag,
                })).ToArray();
            contexts.AddRange(toContexts);

            // If there are BCC and CC options then they must be sent with an email that is sent to the requestor.
            if (sendToRequestorSeparately && !String.IsNullOrWhiteSpace(requestorEmail))
            {
                var cc1 = cc.Distinct().Where(a => a.To.IsValidEmail()).ToArray();
                var bcc1 = bcc.Distinct().Where(a => a.To.IsValidEmail()).ToArray();
                contexts.Add((new UserEmail(request.RequestorId!.Value, requestorEmail, cc1, bcc1), new EmailContextModel(new[] { requestorEmail }, new Dictionary<string, object>(), DateTime.Now)
                {
                    Cc = cc1.Select(v => v.To),
                    Bcc = bcc1.Select(v => v.To),
                    Tag = tag,
                }));
            }
        }

        if (!contexts.Any()) return (ReportStatus.Cancelled, Array.Empty<EmailResponseModel>());

        if (this.Options.UseMailMerge)
        {
            var merge = new EmailMergeModel(request.From ?? this.Options.DefaultFrom, contexts.Select(c => c.Context), subject, body)
            {
                // TODO: Extract values from report settings.
                Encoding = EmailEncodings.Utf8,
                BodyType = EmailBodyTypes.Html,
                Priority = EmailPriorities.Normal,
            };

            var failureCount = 0;
            while (true)
            {
                try
                {
                    var response = await this.Ches.SendEmailAsync(merge);
                    this.Logger.LogInformation("Report sent to CHES.  ReportId:{report}, InstanceId:{instance}", request.ReportId, request.ReportInstanceId);

                    if (request.ReportInstanceId.HasValue)
                    {
                        var document = JsonSerializer.SerializeToDocument(response, _serializationOptions);
                        await updateCallbackAsync(contexts.Select(c => c.User), ReportStatus.Accepted, document);
                    }

                    return (ReportStatus.Accepted, new[] { response });
                }
                catch (ChesException ex)
                {
                    // Retry X times before giving up.
                    failureCount++;
                    if (failureCount >= this.Options.RetryLimit)
                        throw;
                    else
                        this.Logger.LogError(ex, "Failed to send report to CHES. ReportId:{report}, InstanceId:{instance}", request.ReportId, request.ReportInstanceId);

                    // Wait before trying again.
                    await Task.Delay(this.Options.DefaultDelayMS);
                }
            }
        }
        else
        {
            var responses = new List<EmailResponseModel>();
            var failureCount = 0; // Keep track of each failed subscriber email.
            foreach (var (user, context) in contexts)
            {
                failureCount++;
                var retryCount = 0;
                var allUsers = new[] { user }.Concat(user.CC.Concat(user.BCC)).Distinct();
                var allEmails = String.Join(", ", allUsers.Select(u => u.To));
                while (true)
                {
                    try
                    {
                        var email = new EmailModel(request.From ?? this.Options.DefaultFrom, context.To.ToArray(), subject, body)
                        {
                            Cc = context.Cc.ToArray(),
                            Bcc = context.Bcc.ToArray(),
                            // TODO: Extract values from report settings.
                            Encoding = EmailEncodings.Utf8,
                            BodyType = EmailBodyTypes.Html,
                            Priority = EmailPriorities.Normal,
                        };

                        var response = await this.Ches.SendEmailAsync(email);
                        responses.Add(response);

                        failureCount--; // Success, remove from failure count.
                        if (user.UserId != 0)
                        {
                            // Save the status of each email sent.
                            var document = JsonSerializer.SerializeToDocument(response, _serializationOptions);
                            await updateCallbackAsync(allUsers, ReportStatus.Accepted, document);
                        }
                        break;
                    }
                    catch (ChesException ex)
                    {
                        if (user.UserId != 0)
                        {
                            // Save the status of each email sent.
                            var document = JsonSerializer.SerializeToDocument(ex.Data["error"], _serializationOptions);
                            await updateCallbackAsync(allUsers, ReportStatus.Failed, document);
                        }

                        retryCount++;
                        if (retryCount >= this.Options.RetryLimit)
                        {
                            // Escape from retry loop.
                            if (!this.Options.SendToAllSubscribersBeforeFailing)
                                throw;
                            break;
                        }
                        else
                            this.Logger.LogError(ex, "Failed to send report to CHES. ReportId:{report}, InstanceId:{instance}, Emails:{emails}", request.ReportId, request.ReportInstanceId, allEmails);

                        // Wait before trying again.
                        await Task.Delay(this.Options.RetryDelayMS);
                    }
                    catch (Exception ex)
                    {
                        if (user.UserId != 0)
                        {
                            // Save the status of each email sent.
                            var document = JsonSerializer.SerializeToDocument(new { Error = ex.GetAllMessages() }, _serializationOptions);
                            await updateCallbackAsync(allUsers, ReportStatus.Failed, document);
                        }

                        retryCount++;
                        if (retryCount >= this.Options.RetryLimit)
                        {
                            // Escape from retry loop.
                            if (!this.Options.SendToAllSubscribersBeforeFailing)
                                throw;
                            break;
                        }
                        else
                            this.Logger.LogError(ex, "Failed to send report to CHES. ReportId:{report}, InstanceId:{instance}, Emails:{emails}", request.ReportId, request.ReportInstanceId, allEmails);

                        // Wait before trying again.
                        await Task.Delay(this.Options.RetryDelayMS);
                    }
                }
            }
            this.Logger.LogInformation("Report sent to CHES. ReportId:{report}, InstanceId:{instance}", request.ReportId, request.ReportInstanceId);

            return (failureCount > 0 ? ReportStatus.Failed : ReportStatus.Accepted, responses.ToArray());
        }
    }

    /// <summary>
    /// If CHES has been configured to send emails to the user we need to provide an appropriate user.
    /// </summary>
    /// <param name="requestorId"></param>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task HandleChesEmailOverrideAsync(int? requestorId)
    {
        // The requestor becomes the current user.
        var email = this.ChesOptions.OverrideTo ?? "";
        if (requestorId.HasValue)
        {
            var user = await this.Api.GetUserAsync(requestorId.Value);
            if (user != null) email = user.GetEmail();
        }
        var identity = _user.Identity as ClaimsIdentity ?? throw new ConfigurationException("CHES requires an active ClaimsPrincipal");
        identity.RemoveClaim(_user.FindFirst(ClaimTypes.Email));
        identity.AddClaim(new Claim(ClaimTypes.Email, email));
    }
    #endregion
}
