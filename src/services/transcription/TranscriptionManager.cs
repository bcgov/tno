using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using Confluent.Kafka;
using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.API.Areas.Services.Models.Content;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.Core.Processes;
using TNO.Core.Storage;
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.Managers;
using TNO.Services.Transcription.Config;
using TNO.Services.Transcription.Exceptions;
namespace TNO.Services.Transcription;

/// <summary>
/// TranscriptionManager class, provides a Kafka Consumer service which imports audio from all active topics.
/// </summary>
public class TranscriptionManager : ServiceManager<TranscriptionOptions>
{
    #region Variables
    private readonly IS3StorageService _s3StorageService;
    private CancellationTokenSource? _cancelToken;
    private Task? _consumer;
    private readonly TaskStatus[] _notRunning = new TaskStatus[] { TaskStatus.Canceled, TaskStatus.Faulted, TaskStatus.RanToCompletion };
    private readonly WorkOrderStatus[] _ignoreWorkOrders = new WorkOrderStatus[] { WorkOrderStatus.Completed, WorkOrderStatus.Cancelled };
    private int _retries = 0;

    /// <summary>
    /// The name, without its extension, of a file downloaded into a job's temporary directory.
    /// </summary>
    private const string SourceFileName = "source";

    /// <summary>
    /// The name of the audio file extracted into a job's temporary directory.
    /// </summary>
    private const string AudioFileName = "audio.mp3";
    #endregion

    #region Properties
    /// <summary>
    /// get - Kafka Consumer object.
    /// </summary>
    protected IKafkaListener<string, TranscriptRequestModel> Listener { get; private set; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a TranscriptionManager object, initializes with specified parameters.
    /// </summary>
    /// <param name="listener"></param>
    /// <param name="api"></param>
    /// <param name="chesService"></param>
    /// <param name="chesOptions"></param>
    /// <param name="options"></param>
    /// <param name="logger"></param>
    /// <param name="s3StorageService"></param>
    public TranscriptionManager(
        IKafkaListener<string, TranscriptRequestModel> listener,
        IApiService api,
        IChesService chesService,
        IOptions<ChesOptions> chesOptions,
        IOptions<TranscriptionOptions> options,
        ILogger<TranscriptionManager> logger,
        IS3StorageService s3StorageService)
        : base(api, chesService, chesOptions, options, logger)
    {
        this.Listener = listener;
        this.Listener.IsLongRunningJob = true;
        this.Listener.OnError += ListenerErrorHandler;
        this.Listener.OnStop += ListenerStopHandler;
        _s3StorageService = s3StorageService;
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
                    await this.SendErrorEmailAsync("Service had an Unexpected Failure", ex);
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
    protected async Task HandleMessageAsync(ConsumeResult<string, TranscriptRequestModel> result)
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
                var content = await this.Api.FindContentByIdAsync(request.ContentId);
                if (content != null)
                {
                    // If the content was published before the specified offset, ignore it.
                    if (!string.IsNullOrEmpty(Options.OldTnoContentTagName)
                        && content.Tags.Any(x => x.Code.ToUpperInvariant() == Options.OldTnoContentTagName.ToUpperInvariant()))
                    {
                        this.Logger.LogWarning($"The content has been ignored. It was tagged as old TNO content. Key: {result.Message.Key}, Content ID: {request.ContentId}");
                        return;
                    }

                    // TODO: Handle multi-threading so that more than one transcription can be performed at a time.
                    await UpdateTranscriptionAsync(request, content);
                }
                else
                {
                    // Identify requests for transcription for content that does not exist.
                    this.Logger.LogWarning("Content does not exist for this message. Key: {Key}, Content ID: {ContentId}", result.Message.Key, request.ContentId);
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
                await this.SendErrorEmailAsync("HTTP exception while consuming. {response}", ex);
            }
            else
            {
                this.Logger.LogError(ex, "Failed to handle message");
                await this.SendErrorEmailAsync("Failed to handle message", ex);
            }
            ListenerErrorHandler(this, new ErrorEventArgs(ex));
        }
    }

    /// <summary>
    /// Get local temp directory
    /// </summary>
    /// <returns></returns>
    private string GetTempDirectory()
    {
        var tempPath = Path.Join(this.Options.VolumePath, "temp".MakeRelativePath());
        if (!Directory.Exists(tempPath))
        {
            Directory.CreateDirectory(tempPath);
        }
        return tempPath;
    }

    /// <summary>
    /// Create a temporary directory that only one job uses.
    /// </summary>
    /// <returns>The absolute path of the directory.</returns>
    private string CreateJobDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(GetTempDirectory(), Guid.NewGuid().ToString("N"))).FullName;
    }

    /// <summary>
    /// Remove a job's temporary directory and the files in it.
    /// </summary>
    /// <param name="jobDirectory">The directory, or null when the job did not need one.</param>
    private void RemoveJobDirectory(string? jobDirectory)
    {
        if (jobDirectory == null) return;
        try
        {
            if (Directory.Exists(jobDirectory)) Directory.Delete(jobDirectory, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Logger.LogError(ex, "Temporary directory could not be removed.  Path: {path}", jobDirectory);
        }
    }

    /// <summary>
    /// Download a file from S3 into the job's temporary directory.
    /// </summary>
    /// <param name="s3Path">The S3 key of the file.</param>
    /// <param name="jobDirectory">The job's temporary directory.</param>
    /// <returns>The absolute path of the downloaded file, or null when it could not be downloaded.</returns>
    private async Task<string?> DownloadS3FileAsync(string s3Path, string jobDirectory)
    {
        await using var s3FileStream = await _s3StorageService.DownloadFromS3Async(s3Path);
        if (s3FileStream == null)
        {
            this.Logger.LogError("Cannot download file {path} from S3", s3Path);
            return null;
        }

        // The file keeps the extension of its key, which decides whether its audio is extracted.
        var filePath = Path.Combine(jobDirectory, $"{SourceFileName}{Path.GetExtension(s3Path)}");
        await using var fileStream = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write);
        await s3FileStream.CopyToAsync(fileStream);
        this.Logger.LogDebug("S3 file {path} is downloaded to: {file}", s3Path, filePath);
        return filePath;
    }

    /// <summary>
    /// Determine whether the request has work to do: the content is not approved and its work order is neither completed nor cancelled.
    /// The work order of approved content is cancelled.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="content"></param>
    /// <returns>Whether the content is to be transcribed.</returns>
    private async Task<bool> IsTranscriptionWantedAsync(TranscriptRequestModel request, ContentModel content)
    {
        API.Areas.Services.Models.WorkOrder.WorkOrderModel? workOrder;
        if (content.IsApproved)
            workOrder = await UpdateWorkOrderAsync(request, WorkOrderStatus.Cancelled);
        else
            workOrder = request.WorkOrderId > 0 ? await this.Api.FindWorkOrderAsync(request.WorkOrderId) : null;

        if (workOrder == null)
        {
            this.Logger.LogWarning("Request ignored because it does not have a work order.  Content ID: {id}", request.ContentId);
            return false;
        }
        if (workOrder.Status == WorkOrderStatus.Cancelled)
        {
            this.Logger.LogWarning("Work order has been cancelled.  Content ID: {id}", request.ContentId);
            return false;
        }
        return !content.IsApproved && !_ignoreWorkOrders.Contains(workOrder.Status);
    }

    /// <summary>
    /// Make a request to generate a transcription for the specified 'content'.
    /// The approval of the content and the state of its work order are checked before its file is fetched or converted.
    /// Files the job downloads or creates are kept in the job's own temporary directory, which is removed when the job ends.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    private async Task UpdateTranscriptionAsync(TranscriptRequestModel request, ContentModel content)
    {
        var requestContentId = request.ContentId;
        this.Logger.LogInformation("Transcription requested.  Content ID: {Id}", requestContentId);

        if (!await IsTranscriptionWantedAsync(request, content)) return;

        string? jobDirectory = null;
        try
        {
            // TODO: Handle different storage locations.
            // Remote storage locations may not be easily accessible by this service.
            var contentFile = content.FileReferences.FirstOrDefault();
            var storedPath = contentFile?.Path;
            string? sourceFile = null;
            if (contentFile?.IsSyncedToS3 == true)
            {
                storedPath = contentFile.S3Path;
                // An S3 key must be a relative path. The file is downloaded into this job's directory.
                if (StoragePath.IsSafeRelative(contentFile.S3Path))
                {
                    jobDirectory = CreateJobDirectory();
                    sourceFile = await DownloadS3FileAsync(contentFile.S3Path, jobDirectory);
                }
                else
                {
                    this.Logger.LogError("S3 file path is empty or is not a relative path.  Content ID: {Id}, Path: {path}", requestContentId, contentFile.S3Path);
                }
            }
            else
            {
                try
                {
                    // Stored paths are resolved under the volume.
                    sourceFile = MediaFilePlan.Resolve(this.Options.VolumePath, contentFile?.Path);
                }
                catch (ArgumentException ex)
                {
                    this.Logger.LogError("File reference does not resolve under the volume.  Content ID: {Id}, Path: {path}, Details: {details}", requestContentId, contentFile?.Path, ex.Message);
                }
            }

            if (sourceFile == null || !File.Exists(sourceFile))
            {
                var missingPath = sourceFile ?? storedPath ?? "";
                this.Logger.LogError("File does not exist for content. Content ID: {Id}, Path: {path}", requestContentId, missingPath);
                var workOrderFailedException = new FileMissingException(requestContentId, missingPath);
                await this.SendNoticeEmailAsync($"File missing for Content ID: {requestContentId}", workOrderFailedException);
                await UpdateWorkOrderAsync(request, WorkOrderStatus.Failed, workOrderFailedException);
                return;
            }

            // convert to audio if it's video file
            var audioFile = sourceFile;
            var ext = Path.GetExtension(sourceFile).TrimStart('.').ToLower();
            if (this.Options.ConvertToAudio.Contains(ext))
            {
                jobDirectory ??= CreateJobDirectory();
                audioFile = await ExtractAudioAsync(sourceFile, Path.Combine(jobDirectory, AudioFileName));
            }

            if (String.IsNullOrEmpty(audioFile))
            {
                this.Logger.LogError("Transcription failed, audio could not be extracted.  Content ID: {Id}, File: {path}", requestContentId, sourceFile);
                return;
            }

            this.Logger.LogInformation("Validating work order.  Content ID: {Id}, Path: {file}", requestContentId, audioFile);
            var workOrder = await UpdateWorkOrderAsync(request, WorkOrderStatus.InProgress);
            if (workOrder?.Status == WorkOrderStatus.InProgress)
            {
                var original = content.Body;
                var fileBytes = await File.ReadAllBytesAsync(audioFile);
                var transcript = await RequestTranscriptionAsync(requestContentId, fileBytes); // TODO: Extract language from data source.

                // Fetch latest work order to ensure they haven't changed during transcription process.
                workOrder = await this.Api.FindWorkOrderAsync(workOrder.Id);
                if (workOrder?.Status == WorkOrderStatus.Cancelled)
                {
                    this.Logger.LogWarning("Work order has been cancelled during transcription process.  Content ID: {id}, File: {path}", requestContentId, audioFile);
                }
                else
                {
                    // Fetch content again because it may have been updated by an external source.
                    // This can introduce issues if the transcript has been edited as now it will overwrite what was changed.
                    content = (await this.Api.FindContentByIdAsync(requestContentId))!;
                    if (content != null && !String.IsNullOrWhiteSpace(transcript) && !content.IsApproved)
                    {
                        // The transcription may have been edited during this process and now those changes will be lost.
                        if (String.CompareOrdinal(original, content.Body) != 0) this.Logger.LogWarning("Transcription will be overwritten.  Content ID: {Id}", requestContentId);

                        content.Body = GetFormattedTranscript(transcript);
                        await this.Api.UpdateContentAsync(content); // TODO: This can result in an editor getting a optimistic concurrency error.
                        this.Logger.LogInformation("Transcription updated.  Content ID: {Id}", requestContentId);

                        await UpdateWorkOrderAsync(request, WorkOrderStatus.Completed);
                    }
                    else if (content != null && content.IsApproved)
                    {
                        this.Logger.LogWarning("Content is approved, transcription will not be updated.  Content ID: {Id}", requestContentId);
                        await UpdateWorkOrderAsync(request, WorkOrderStatus.Cancelled);
                    }
                    else if (String.IsNullOrWhiteSpace(transcript))
                    {
                        this.Logger.LogWarning("Content did not generate a transcript. Content ID: {Id}", requestContentId);
                        var emptyTranscriptException = new EmptyTranscriptException(requestContentId);
                        await UpdateWorkOrderAsync(request, WorkOrderStatus.Failed, emptyTranscriptException);
                    }
                    else
                    {
                        // The content is no longer available for some reason.
                        this.Logger.LogError("Content no longer exists. Content ID: {Id}", requestContentId);
                        var contentNotFoundException = new ContentNotFoundException(requestContentId);
                        await UpdateWorkOrderAsync(request, WorkOrderStatus.Failed, contentNotFoundException);
                    }
                }
            }
            else if (workOrder?.Status == WorkOrderStatus.Cancelled)
            {
                this.Logger.LogWarning("Work order has been cancelled.  Content ID: {id}, File: {path}", requestContentId, audioFile);
            }
            else if (workOrder == null)
            {
                this.Logger.LogWarning("Request ignored because it does not have a work order.  Content ID: {id}, File: {path}", requestContentId, audioFile);
            }
        }
        finally
        {
            RemoveJobDirectory(jobDirectory);
        }
    }

    /// <summary>
    /// Format the transcript to include newlines.
    /// </summary>
    /// <param name="transcript"></param>
    /// <returns></returns>
    private static string GetFormattedTranscript(string transcript)
    {
        var result = transcript;
        if (!string.IsNullOrWhiteSpace(result))
        {
            var pattern = @"\.[A-Z0-9]";
            var matches = Regex.Matches(result, pattern);
            foreach (var match in matches.Cast<Match>())
            {
                result = result.Replace(match.Value, match.Value[0] + Environment.NewLine + match.Value[1]);
            }
        }
        return result;
    }

    /// <summary>
    /// Update the work order (if it exists) with the specified 'status'.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="status"></param>
    /// <returns>Whether a work order exists or is not required.</returns>
    private async Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> UpdateWorkOrderAsync(TranscriptRequestModel request, WorkOrderStatus status, Exception? reason = null)
    {
        if (request.WorkOrderId > 0)
        {
            var workOrder = await this.Api.FindWorkOrderAsync(request.WorkOrderId);
            if (workOrder != null && !_ignoreWorkOrders.Contains(workOrder.Status))
            {
                workOrder.Status = status;
                workOrder = await this.Api.UpdateWorkOrderAsync(workOrder);

                if (status == WorkOrderStatus.Failed && reason != null)
                {
                    await this.SendErrorEmailAsync($"Work order failed for Content ID: {request.ContentId}", reason);
                    this.Logger.LogError(reason, "Work order failed for Content ID: {ContentId}", request.ContentId);
                }
            }
            return workOrder;
        }
        return null;
    }

    /// <summary>
    /// Stream the audio file to Azure and return the speech to text output.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="data"></param>
    /// <param name="language"></param>
    /// <returns></returns>
    protected virtual async Task<string> RequestTranscriptionAsync(long id, byte[] data, string language = "en-CA")
    {
        var sem = new Semaphore(0, 1);
        var sb = new StringBuilder();
        var config = SpeechTranslationConfig.FromSubscription(this.Options.AzureCognitiveServicesKey, this.Options.AzureRegion);
        config.SpeechRecognitionLanguage = language;

        // TODO: media format should be based on configuration
        var audioStreamFormat = AudioStreamFormat.GetCompressedFormat(AudioStreamContainerFormat.MP3);

        using var audioStream = PushAudioInputStream.CreatePushStream(audioStreamFormat);
        var audioConfig = AudioConfig.FromStreamInput(audioStream);
        using var recognizer = new SpeechRecognizer(config, audioConfig);

        audioStream.Write(data);

        recognizer.Recognized += (s, e) =>
        {
            var result = e.Result;
            if (result.Reason == ResultReason.RecognizedSpeech)
            {
                sb.Append(result.Text);
                this.Logger.LogDebug("Speech transcription process. Content: {id}, \"{text}...\"", id, result.Text?[0..Math.Min(result.Text.Length, 25)]);
            }
            // TODO: Handle other reasons.
        };

        recognizer.Canceled += (s, e) =>
        {
            if (e.Reason == CancellationReason.Error)
            {
                sb.AppendLine("*** SPEECH TRANSCRIPTION ERROR ***");
                this.Logger.LogError("Speech transcription error. Content: {id}, {details}", id, e.ErrorDetails);
                this.State.RecordFailure();
            }
            sem.Release();
        };

        recognizer.SessionStopped += (s, e) =>
        {
            this.Logger.LogDebug("Speech session stopped. Content: {id}", id);
            sem.Release();
        };

        // Starts continuous recognition.
        // Uses StopContinuousRecognitionAsync() to stop recognition.
        await recognizer.StartContinuousRecognitionAsync().ConfigureAwait(false);
        audioStream.Close();
        sem.WaitOne();

        // Stops recognition.
        await recognizer.StopContinuousRecognitionAsync().ConfigureAwait(false);

        return sb.ToString();
    }

    /// <summary>
    /// Extract the audio of a file by starting ffmpeg with its argument list.
    /// </summary>
    /// <param name="srcFile">Absolute path of the source file</param>
    /// <param name="destFile">Absolute path of the audio file to create</param>
    /// <returns>The path of the audio file, or empty when the audio was not extracted.</returns>
    private async Task<string> ExtractAudioAsync(string srcFile, string destFile)
    {
        this.Logger.LogInformation("Converting file.  File: {file}", srcFile);
        ProcessResult result;
        try
        {
            var options = new ProcessRunOptions { Timeout = this.Options.GetAudioExtractionTimeout() };
            result = await ProcessRunner.RunAsync(this.Options.FFmpegPath, FfmpegArguments.ExtractAudio(srcFile, destFile), options);
        }
        catch (Exception ex) when (ex is TimeoutException or Win32Exception or InvalidOperationException)
        {
            // ffmpeg ran longer than its time limit, or could not be started.
            this.Logger.LogError(ex, "File conversion error.  File: {file}", srcFile);
            return string.Empty;
        }

        if (result.ExitCode != 0)
        {
            this.Logger.LogError("File conversion error. Error code: {errorcode}, Details: {details}", result.ExitCode, result.StandardError);
            return string.Empty;
        }

        this.Logger.LogDebug("File conversion details: {output}", result.StandardError);
        return destFile;
    }
    #endregion
}
