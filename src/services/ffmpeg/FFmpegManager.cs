using System.Collections.Concurrent;
using Confluent.Kafka;
using FTTLib;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.API.Areas.Services.Models.Content;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Core.Exceptions;
using TNO.Core.Processes;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.FFmpeg.Config;
using TNO.Services.Managers;

namespace TNO.Services.FFmpeg;

/// <summary>
/// FFmpegManager class, provides a Kafka Consumer service which imports audio from all active topics.
/// </summary>
public class FFmpegManager : ServiceManager<FFmpegOptions>
{
    #region Variables
    private CancellationTokenSource? _cancelToken;
    private Task? _consumer;
    private readonly TaskStatus[] _notRunning = new TaskStatus[] { TaskStatus.Canceled, TaskStatus.Faulted, TaskStatus.RanToCompletion };
    private readonly WorkOrderStatus[] _activeWorkOrders = new WorkOrderStatus[] { WorkOrderStatus.Submitted, WorkOrderStatus.InProgress };
    private int _retries = 0;

    /// <summary>
    /// The contents a handler is working on. A content is handled by one handler at a time.
    /// </summary>
    private readonly ConcurrentDictionary<long, byte> _contentsInProgress = new();

    /// <summary>
    /// The note on the work order of a file reference that does not resolve under the volume.
    /// </summary>
    public const string UnresolvedReferenceNote = "The file reference does not name a file under the storage volume.";
    #endregion

    #region Properties
    /// <summary>
    /// get - Kafka Consumer object.
    /// </summary>
    protected IKafkaListener<string, IndexRequestModel> Listener { get; private set; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a FFmpegManager object, initializes with specified parameters.
    /// </summary>
    /// <param name="listener"></param>
    /// <param name="api"></param>
    /// <param name="options"></param>
    /// <param name="logger"></param>
    public FFmpegManager(
        IKafkaListener<string, IndexRequestModel> listener,
        IApiService api,
        IChesService chesService,
        IOptions<ChesOptions> chesOptions,
        IOptions<FFmpegOptions> options,
        ILogger<FFmpegManager> logger)
            : base(api, chesService, chesOptions, options, logger)
    {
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
            if (this.State.Status == ServiceStatus.RequestSleep || this.State.Status == ServiceStatus.RequestPause || this.State.Status == ServiceStatus.RequestFailed)
            {
                // An API request or failures have requested the service to stop.
                this.Logger.LogInformation("The service is stopping: '{Status}'", this.State.Status);
                this.State.Stop();

                // The service is stopping or has stopped, consume should stop too.
                this.Listener.Stop();
            }
            else if (this.State.Status != ServiceStatus.Running)
            {
                this.Logger.LogDebug("The service is not running: '{Status}'", this.State.Status);
            }
            else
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
                }
            }

            // The delay ensures we don't have a run away thread.
            this.Logger.LogDebug("Service sleeping for {delay} ms", delay);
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
            _cancelToken?.IsCancellationRequested == false)
        {
            await this.Listener.ConsumeAsync(HandleMessageAsync, _cancelToken.Token);
        }

        // The service is stopping or has stopped, consume should stop too.
        this.Listener.Stop();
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

        if (e.GetException() is ConsumeException consume)
        {
            if (consume.Error.IsFatal)
                this.Listener.Stop();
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
    /// Retrieve a file from storage and send to Microsoft Cognitive Services. Obtain
    /// the transcription and update the content record accordingly.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    protected async Task HandleMessageAsync(ConsumeResult<string, IndexRequestModel> result)
    {
        try
        {
            var request = result.Message.Value;
            // The service has stopped, so to should consuming messages.
            if (this.State.Status != ServiceStatus.Running)
            {
                this.Listener.Stop();
                this.State.Stop();
            }
            else
            {
                // The content is claimed before it is read, so everything this handler decides from is read while no other handler works on it.
                if (!_contentsInProgress.TryAdd(request.ContentId, 0))
                {
                    this.Logger.LogInformation("Content is already being converted, message skipped. Content ID: {id}, Key: {key}", request.ContentId, result.Message.Key);
                }
                else
                {
                    try
                    {
                        var content = await this.Api.FindContentByIdAsync(request.ContentId);
                        if (content != null)
                        {
                            await UpdateAVAsync(request, content);
                        }
                        else
                        {
                            // Identify requests for transcription for content that does not exist.
                            this.Logger.LogWarning("Content does not exist for this message. Key: {Key}, Content ID: {ContentId}", result.Message.Key, request.ContentId);
                        }
                    }
                    finally
                    {
                        _contentsInProgress.TryRemove(request.ContentId, out _);
                    }
                }

                // Inform Kafka this message is completed.
                this.Listener.Commit(result);
                this.Listener.Resume();

                // Successful run clears any errors.
                this.State.ResetFailures();
                _retries = 0;
            }
        }
        catch (Exception ex)
        {
            if (ex is HttpClientRequestException httpEx)
            {
                this.Logger.LogError(ex, "HTTP exception while consuming. {response}", httpEx.Data["body"] ?? "");
            }
            else
            {
                this.Logger.LogError(ex, "Failed to handle message");
            }
            ListenerErrorHandler(this, new ErrorEventArgs(ex));
        }
    }

    /// <summary>
    /// Make a request to generate a transcription for the specified 'content'.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    private async Task UpdateAVAsync(IndexRequestModel request, ContentModel content)
    {
        // TODO: Handle different storage locations.
        // Remote storage locations may not be easily accessible by this service.
        var fileRef = content.FileReferences.FirstOrDefault();
        if (fileRef != null)
        {
            // Check if there is already a work order processing or processed this content.
            var workOrders = await this.Api.FindWorkOrderForContentIdAsync(content.Id);
            if (workOrders.Any(wo => wo.WorkType == WorkOrderType.FFmpeg && _activeWorkOrders.Contains(wo.Status))) return;

            // Only references with a converter for their media type and extension are converted.
            var sourceExt = Path.GetExtension(fileRef.Path);
            var process = this.Options.Converters.FirstOrDefault(c => c.MediaTypeId == content.MediaTypeId && c.FromFormat.Equals(sourceExt, StringComparison.OrdinalIgnoreCase));
            if (process == null) return;

            string sourcePath;
            try
            {
                // Stored paths are resolved under the volume.
                sourcePath = MediaFilePlan.Resolve(this.Options.VolumePath, fileRef.Path);
            }
            catch (ArgumentException ex)
            {
                // A content has one failed work order for a reference that does not resolve, however many messages arrive for it.
                if (workOrders.Any(wo => wo.WorkType == WorkOrderType.FFmpeg && wo.Status == WorkOrderStatus.Failed && wo.Note == UnresolvedReferenceNote))
                {
                    this.Logger.LogDebug("File reference does not resolve under the volume and already has a failed work order. Content ID: {Id}, Path: {path}", request.ContentId, fileRef.Path);
                    return;
                }
                this.Logger.LogError("File reference does not resolve under the volume. Content ID: {Id}, Path: {path}, Details: {details}", request.ContentId, fileRef.Path, ex.Message);
                await AddWorkOrderAsync(request, content, WorkOrderStatus.Failed, UnresolvedReferenceNote);
                return;
            }

            if (File.Exists(sourcePath))
            {
                var workOrder = await AddWorkOrderAsync(request, content) ?? throw new InvalidOperationException("Work order failed to be returned by API");
                var contentType = !String.IsNullOrWhiteSpace(process.ToContentType) ? process.ToContentType : FTT.GetMimeType(process.ToFormat.Replace(".", ""));

                try
                {
                    this.Logger.LogInformation("Converting file. Content ID: {Id}, Path: {path}", request.ContentId, sourcePath);
                    var newFile = await ConvertFile(sourcePath, process.ToFormat);
                    if (!String.IsNullOrEmpty(newFile))
                    {
                        this.Logger.LogInformation("Content has been processed.  Content ID: {id}, Path: {path}", request.ContentId, fileRef.Path);
                        var retryCount = 1;

                        while (workOrder.Status != WorkOrderStatus.Completed || retryCount <= this.Options.RetryUpdateLimit)
                        {
                            // keep trying until successful or give up after retry limit.
                            // Optimistic concurrency is causing issues.
                            try
                            {
                                content = await this.Api.FindContentByIdAsync(request.ContentId) ?? throw new InvalidOperationException("Unable to fetch latest version of content");
                                fileRef = content.FileReferences.FirstOrDefault() ?? throw new InvalidOperationException("Content is missing a file reference");
                                // Only the last extension of the stored path changes.
                                fileRef.Path = Path.ChangeExtension(fileRef.Path, ToExtension(process.ToFormat));
                                fileRef.FileName = Path.GetFileName(fileRef.Path);
                                fileRef.ContentType = contentType;

                                await this.Api.UpdateFileAsync(content, true, request.RequestorId);
                                workOrder.Status = WorkOrderStatus.Completed;
                                await this.Api.UpdateWorkOrderAsync(workOrder);
                                // File.Delete(sourcePath); // TODO: Delete old file
                                retryCount++;
                            }
                            catch (Exception ex)
                            {
                                this.Logger.LogError(ex, "Update content failed.  Content ID: {id}, Path: {path}", request.ContentId, fileRef.Path);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    this.Logger.LogError(ex, "Converter failed.  Content ID: {id}, Path: {path}", request.ContentId, fileRef.Path);
                    workOrder.Status = WorkOrderStatus.Failed;
                    await this.Api.UpdateWorkOrderAsync(workOrder);
                }
            }
            else
            {
                this.Logger.LogError("File does not exist for content. Content ID: {Id}, Path: {path}", request.ContentId, sourcePath);
            }
        }
    }

    /// <summary>
    /// Add the work order with the specified 'status'.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="content"></param>
    /// <param name="status"></param>
    /// <param name="note"></param>
    /// <returns>Whether a work order exists or is not required.</returns>
    private async Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> AddWorkOrderAsync(IndexRequestModel request, ContentModel content, WorkOrderStatus status = WorkOrderStatus.InProgress, string note = "")
    {
        var configuration = new Dictionary<string, object>();
        configuration.Add("contentId", content.Id);
        configuration.Add("headline", content.Headline);
        var workOrder = new API.Areas.Services.Models.WorkOrder.WorkOrderModel()
        {
            WorkType = WorkOrderType.FFmpeg,
            Status = status,
            ContentId = request.ContentId,
            Note = note,
            Configuration = configuration,
        };
        return await this.Api.AddWorkOrderAsync(workOrder);
    }

    /// <summary>
    /// Convert file to the specified type.
    /// The output is written beside the source, with only the last extension changed.
    /// </summary>
    /// <param name="sourceFile">Absolute path of the file to convert</param>
    /// <param name="fileExtension">Output file type</param>
    /// <returns>audio file name</returns>
    private async Task<string> ConvertFile(string sourceFile, string fileExtension)
    {
        var destFile = MediaFilePlan.OutputFor(sourceFile, ToExtension(fileExtension));
        var options = new ProcessRunOptions { Timeout = this.Options.GetConversionTimeout() };
        var result = await ProcessRunner.RunAsync(this.Options.FFmpegPath, FfmpegArguments.Convert(sourceFile, destFile), options);
        if (result.ExitCode != 0)
        {
            this.Logger.LogError("File conversion error. Error code: {error}, Details: {details}", result.ExitCode, result.StandardError);
        }
        return result.ExitCode == 0 ? destFile : String.Empty;
    }

    /// <summary>
    /// The converter's format as an extension with its leading '.'.
    /// </summary>
    /// <param name="format"></param>
    /// <returns></returns>
    private static string ToExtension(string format)
    {
        return format.StartsWith('.') ? format : $".{format}";
    }
    #endregion
}
