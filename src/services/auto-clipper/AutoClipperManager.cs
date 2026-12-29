using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Confluent.Kafka;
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
using TNO.Services.AutoClipper.Azure;
using TNO.Services.AutoClipper.Config;
using TNO.Services.AutoClipper.Exceptions;
using TNO.Services.AutoClipper.LLM;
using TNO.Services.AutoClipper.Pipeline;
using TNO.Services.Managers;
using TNO.Services.Runners;

namespace TNO.Services.AutoClipper;

/// <summary>
/// AutoClipperManager class, provides a Kafka Consumer service which imports audio from all active topics.
/// </summary>
public class AutoClipperManager : ServiceManager<AutoClipperOptions>
{
    #region Variables
    private readonly IS3StorageService _s3StorageService;
    private readonly ClipProcessingPipeline _processingPipeline;
    private readonly IStationConfigurationService _stationConfiguration;
    private CancellationTokenSource? _cancelToken;
    private Task? _consumer;
    private readonly TaskStatus[] _notRunning = new TaskStatus[] { TaskStatus.Canceled, TaskStatus.Faulted, TaskStatus.RanToCompletion };
    private readonly WorkOrderStatus[] _ignoreWorkOrders = new WorkOrderStatus[] { WorkOrderStatus.Completed, WorkOrderStatus.Cancelled };
    private int _retries = 0;
    private string? _etag = null;
    private API.Areas.Editor.Models.Tag.TagModel[]? _tags = [];
    #endregion

    #region Properties
    /// <summary>
    /// get - Kafka Consumer object.
    /// </summary>
    protected IKafkaListener<string, ClipRequestModel> Listener { get; private set; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a AutoClipperManager object, initializes with specified parameters.
    /// </summary>
    /// <param name="listener"></param>
    /// <param name="api"></param>
    /// <param name="chesService"></param>
    /// <param name="chesOptions"></param>
    /// <param name="options"></param>
    /// <param name="logger"></param>
    /// <param name="s3StorageService"></param>
    public AutoClipperManager(
        IKafkaListener<string, ClipRequestModel> listener,
        ClipProcessingPipeline processingPipeline,
        IStationConfigurationService stationConfigurationService,
        IApiService api,
        IChesService chesService,
        IOptions<ChesOptions> chesOptions,
        IOptions<AutoClipperOptions> options,
        ILogger<AutoClipperManager> logger,
        IS3StorageService s3StorageService)
        : base(api, chesService, chesOptions, options, logger)
    {
        this.Listener = listener;
        this.Listener.IsLongRunningJob = true;
        this.Listener.OnError += ListenerErrorHandler;
        this.Listener.OnStop += ListenerStopHandler;
        _s3StorageService = s3StorageService;
        _processingPipeline = processingPipeline;
        _stationConfiguration = stationConfigurationService;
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
                        await GetTagsAsync();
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
    /// Get an array of tags from the API.
    /// </summary>
    /// <returns></returns>
    private async Task GetTagsAsync()
    {
        // Fetch tags once for all clips from the API.
        var tagsResponse = await this.Api.GetTagsResponseWithEtagAsync(_etag ?? "");
        if (tagsResponse != null && tagsResponse.StatusCode == System.Net.HttpStatusCode.OK)
        {
            _tags = await this.Api.GetResponseDataAsync<API.Areas.Editor.Models.Tag.TagModel[]>(tagsResponse);
            _etag = this.Api.GetResponseEtag(tagsResponse);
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
    private async Task HandleMessageAsync(ConsumeResult<string, ClipRequestModel> result)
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
                    // TODO: Handle multi-threading so that more than one transcription can be performed at a time.
                    await ProcessClipRequestAsync(request, content);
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
    /// The path of a new temporary directory for one clip request, under the 'temp' folder of the volume.
    /// The directory is created when the first file is written to it and removed when the request ends.
    /// </summary>
    /// <returns></returns>
    private string GetJobDirectory()
    {
        return Path.Join(this.Options.VolumePath, "temp", Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Remove the temporary directory of a clip request and every file in it.
    /// </summary>
    /// <param name="jobDirectory"></param>
    private void RemoveJobDirectory(string jobDirectory)
    {
        try
        {
            if (Directory.Exists(jobDirectory)) Directory.Delete(jobDirectory, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Logger.LogWarning(ex, "Failed to remove the temporary directory {Path}", jobDirectory);
        }
    }

    /// <summary>
    /// Clean up temp files that are downloaded from s3 or generated from downloaded s3 file
    /// </summary>
    /// <param name="files"></param>
    private static void CleanupS3Files(params string[] files)
    {
        foreach (var file in files)
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>
    /// Download S3 files
    /// </summary>
    /// <param name="s3Path"></param>
    /// <param name="jobDirectory">The temporary directory of the clip request.</param>
    /// <returns></returns>
    private async Task<string> DownloadS3File(string? s3Path, string jobDirectory)
    {
        if (!string.IsNullOrEmpty(s3Path))
        {
            var tempDir = Directory.CreateDirectory(jobDirectory).FullName;
            var s3FileStream = await _s3StorageService.DownloadFromS3Async(s3Path);
            if (s3FileStream != null)
            {
                var fileName = Path.GetFileName(s3Path);
                var tmpFilePath = Path.Combine(tempDir, fileName);
                if (File.Exists(tmpFilePath))
                {
                    File.Delete(tmpFilePath);
                }

                using (var fileStream = new FileStream(tmpFilePath, FileMode.Create, FileAccess.Write))
                {
                    s3FileStream.CopyTo(fileStream);
                    this.Logger.LogDebug("S3 file {path} is downloaded to: {file}", s3Path, tmpFilePath);
                    return tmpFilePath;
                }
            }
            else
            {
                this.Logger.LogError("Cannot download file {file} from S3", s3Path);
            }
        }
        else
        {
            this.Logger.LogError("S3 file path is empty.");
        }
        return string.Empty;
    }

    /// <summary>
    /// Delete any files that were copied or generated.
    /// </summary>
    /// <param name="generatedClipFiles"></param>
    /// <param name="isSyncedToS3"></param>
    /// <param name="downloadedFile"></param>
    /// <returns></returns>
    private static async Task CleanUpFilesAsync(IEnumerable<string> generatedClipFiles, bool isSyncedToS3, string downloadedFile)
    {
        CleanupLocalFiles(generatedClipFiles);
        CleanupTemporaryFiles(isSyncedToS3, downloadedFile);
    }

    /// <summary>
    /// Make a request to generate a transcription for the specified 'content'.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    internal async Task ProcessClipRequestAsync(ClipRequestModel request, ContentModel content)
    {
        var jobDirectory = GetJobDirectory();
        try
        {
            await ProcessClipRequestAsync(request, content, jobDirectory);
        }
        finally
        {
            RemoveJobDirectory(jobDirectory);
        }
    }

    /// <summary>
    /// Make a request to generate a transcription for the specified 'content', keeping downloaded files in 'jobDirectory'.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="content"></param>
    /// <param name="jobDirectory">The temporary directory of this request.</param>
    /// <returns></returns>
    private async Task ProcessClipRequestAsync(ClipRequestModel request, ContentModel content, string jobDirectory)
    {
        var requestContentId = request.ContentId;
        this.Logger.LogInformation("Auto clipper request received.  Content ID: {Id}", requestContentId);

        var contentFile = content.FileReferences.FirstOrDefault();
        var relativePath = contentFile?.Path;
        var clipSourcePath = string.Empty;
        if (!string.IsNullOrWhiteSpace(relativePath))
        {
            try
            {
                clipSourcePath = MediaFilePlan.Resolve(this.Options.VolumePath, relativePath);
            }
            catch (ArgumentException ex)
            {
                // Files are read only from under the volume; a reference that does not resolve there is treated as a missing file.
                this.Logger.LogError(ex, "File reference does not resolve under the volume. Content ID: {Id}, Path: {Path}", requestContentId, relativePath);
            }
        }
        var isSyncedToS3 = contentFile?.IsSyncedToS3 == true;
        var downloadedFile = string.Empty;
        var generatedClipFiles = new List<string>();

        var storedPath = relativePath;
        if (isSyncedToS3)
        {
            // Only the file downloaded from S3 may become the source; the S3 path is used as the S3 key only.
            clipSourcePath = string.Empty;
            storedPath = contentFile?.S3Path;
            if (StoragePath.IsSafeRelative(contentFile?.S3Path))
            {
                downloadedFile = await DownloadS3File(contentFile.S3Path, jobDirectory);
                if (!string.IsNullOrWhiteSpace(downloadedFile))
                {
                    clipSourcePath = downloadedFile;
                }
            }
            else
            {
                this.Logger.LogError("S3 file path is empty or is not a relative path.  Content ID: {Id}, Path: {Path}", requestContentId, contentFile?.S3Path);
            }
        }

        // If the file doesn't exist don't continue.
        if (string.IsNullOrEmpty(clipSourcePath) || !File.Exists(clipSourcePath))
        {
            var missingPath = string.IsNullOrEmpty(clipSourcePath) ? storedPath ?? string.Empty : clipSourcePath;
            this.Logger.LogError("File does not exist for content. Content ID: {Id}, Path: {Path}", requestContentId, missingPath);
            var workOrderFailedException = new FileMissingException(requestContentId, missingPath);
            await this.SendNoticeEmailAsync($"File missing for Content ID: {requestContentId}", workOrderFailedException);
            await UpdateWorkOrderAsync(request, WorkOrderStatus.Failed, workOrderFailedException);
            return;
        }

        // When a work order has been cancelled don't continue.
        var workOrder = await UpdateWorkOrderAsync(request, content.IsApproved ? WorkOrderStatus.Cancelled : WorkOrderStatus.InProgress);
        var originalBody = content.Body;
        if (workOrder?.Status != WorkOrderStatus.InProgress)
        {
            if (workOrder?.Status == WorkOrderStatus.Cancelled)
                this.Logger.LogWarning("Work order has been cancelled.  Content ID: {id}", requestContentId);
            else
                this.Logger.LogWarning("Request ignored because it does not have a work order.  Content ID: {id}", requestContentId);
            await CleanUpFilesAsync(generatedClipFiles, isSyncedToS3, downloadedFile);
            return;
        }

        // Send file to Azure Speech Services for transcription.
        // Then send transcription to Azure Open AI to extract separate stories from the transcription.
        var stationCode = content.Source?.Code ?? content.Source?.Name ?? "default";
        var stationProfile = _stationConfiguration.GetProfile(stationCode);
        var targetSampleRate = stationProfile.Transcription.SampleRate > 0 ? stationProfile.Transcription.SampleRate : stationProfile.SampleRate;
        var processingContext = new ClipProcessingContext(
            clipSourcePath,
            stationProfile,
            request,
            targetSampleRate);
        var pipelineResult = await _processingPipeline.ExecuteAsync(processingContext, _cancelToken?.Token ?? CancellationToken.None);
        var segments = pipelineResult.Segments;
        var clipDefinitions = pipelineResult.ClipDefinitions?.OrderBy(c => c.Start).ToArray() ?? [];

        // If there were no segments in the transcript don't continue.
        if (segments.Count == 0)
        {
            var exception = new EmptyTranscriptException(requestContentId);
            await UpdateWorkOrderAsync(request, WorkOrderStatus.Failed, exception);
            await CleanUpFilesAsync(generatedClipFiles, isSyncedToS3, downloadedFile);
            return;
        }

        // If the work order has been cancelled, don't continue.
        workOrder = await this.Api.FindWorkOrderAsync(workOrder.Id);
        if (workOrder?.Status == WorkOrderStatus.Cancelled)
        {
            this.Logger.LogWarning("Work order has been cancelled during processing.  Content ID: {id}", requestContentId);
            await CleanUpFilesAsync(generatedClipFiles, isSyncedToS3, downloadedFile);
            return;
        }

        // If content doesn't exist, don't continue.
        content = (await this.Api.FindContentByIdAsync(requestContentId))!;
        if (content == null)
        {
            var exception = new ContentNotFoundException(requestContentId);
            await UpdateWorkOrderAsync(request, WorkOrderStatus.Failed, exception);
            await CleanUpFilesAsync(generatedClipFiles, isSyncedToS3, downloadedFile);
            return;
        }

        // Generate the full transcript.
        var transcriptBody = BuildTranscriptDocument(segments);
        if (!string.Equals(originalBody, content.Body, StringComparison.Ordinal))
            this.Logger.LogWarning("Transcript will be overwritten.  Content ID: {Id}", requestContentId);

        // If content transcript has been approved do not update the transcript on the original story.
        if (!content.IsApproved)
        {
            content.Body = transcriptBody;
            await this.Api.UpdateContentAsync(content);
            this.Logger.LogInformation("Primary transcript updated.  Content ID: {Id}", requestContentId);
        }

        // For each separate story identified, create a new story and send it to the API.
        for (var clipIndex = 0; clipIndex < clipDefinitions.Length; clipIndex++)
        {
            try
            {
                var definition = clipDefinitions[clipIndex];
                var normalized = NormalizeClipDefinition(definition, segments);
                if (normalized == null)
                {
                    this.Logger.LogWarning("Skipped invalid clip definition for content {Id}", requestContentId);
                    continue;
                }

                var clipTranscriptSegments = ExtractTranscriptRange(segments, normalized.Start, normalized.End);
                if (clipTranscriptSegments.Length == 0)
                {
                    this.Logger.LogWarning("No transcript rows found for clip {clip}", definition.Title);
                    continue;
                }

                var clipTranscript = BuildTranscriptDocument(clipTranscriptSegments);
                if (string.IsNullOrWhiteSpace(clipTranscript))
                {
                    this.Logger.LogWarning("Empty transcript for clip definition {clip}", definition.Title);
                    continue;
                }

                var clipPath = await CreateClipFileAsync(this.Options, clipSourcePath, $"autoclip_{requestContentId}", normalized.Start, normalized.End, _cancelToken?.Token ?? CancellationToken.None);
                generatedClipFiles.Add(clipPath);

                await CreateClipContentAsync(content, normalized, clipTranscript, clipPath, clipIndex);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to generate clip media for content {Id}", requestContentId);
                continue;
            }
        }

        await UpdateWorkOrderAsync(request, WorkOrderStatus.Completed);
        await CleanUpFilesAsync(generatedClipFiles, isSyncedToS3, downloadedFile);
    }

    private static ClipDefinition? NormalizeClipDefinition(ClipDefinition definition, IReadOnlyList<TimestampedTranscript> segments)
    {
        if (segments.Count == 0) return null;
        var maxEnd = segments[^1].End;
        var start = definition.Start < TimeSpan.Zero ? TimeSpan.Zero : definition.Start;
        var end = definition.End > maxEnd ? maxEnd : definition.End;
        if (end <= start) return null;

        var first = segments.FirstOrDefault(s => s.End > start);
        var last = segments.LastOrDefault(s => s.Start < end);
        if (first == null || last == null) return null;
        start = first.Start;
        end = last.End;
        if (end <= start) return null;

        return definition with { Start = start, End = end };
    }

    private static TimestampedTranscript[] ExtractTranscriptRange(IReadOnlyList<TimestampedTranscript> segments, TimeSpan start, TimeSpan end)
    {
        return [.. segments.Where(s => s.End > start && s.Start < end)];
    }

    /// <summary>
    /// Copy the part of 'srcFile' from 'start' to 'end' into a new clip beside it, with ffmpeg.
    /// </summary>
    /// <param name="options">The ffmpeg executable and the time limit for one clip.</param>
    /// <param name="srcFile">Absolute path to the source file.</param>
    /// <param name="outputPrefix">The start of the clip's file name.</param>
    /// <param name="start"></param>
    /// <param name="end"></param>
    /// <param name="cancellationToken"></param>
    /// <returns>The path of the clip.</returns>
    /// <exception cref="InvalidOperationException">ffmpeg failed.</exception>
    /// <exception cref="TimeoutException">ffmpeg did not finish within 'ClipTimeoutMinutes'; it was stopped.</exception>
    internal static async Task<string> CreateClipFileAsync(AutoClipperOptions options, string srcFile, string outputPrefix, TimeSpan start, TimeSpan end, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(srcFile) ?? Path.GetTempPath();
        var ext = Path.GetExtension(srcFile);
        var clipName = $"{outputPrefix}_{Guid.NewGuid():N}{ext}";
        var clipPath = Path.Combine(directory, clipName);
        var duration = Math.Max(1, (end - start).TotalSeconds);
        var arguments = FfmpegArguments.AutoClip(srcFile, start.TotalSeconds, duration, clipPath);
        var result = await ProcessRunner.RunAsync(options.FFmpegPath, arguments, new ProcessRunOptions { Timeout = options.GetClipTimeout() }, cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg failed to create clip: {result.StandardError}");
        return clipPath;
    }

    private async Task CreateClipContentAsync(ContentModel parentContent, ClipDefinition definition, string transcriptBody, string clipPath, int clipIndex)
    {
        var clipContent = BuildClipContentModel(parentContent, definition, transcriptBody, clipIndex);
        var created = await this.Api.AddContentAsync(clipContent);
        if (created == null) return;

        await using var clipStream = File.OpenRead(clipPath);
        created = await this.Api.UploadFileAsync(created.Id, created.Version ?? 0, clipStream, Path.GetFileName(clipPath));
        this.Logger.LogInformation("Clip content created. Parent Content: {ParentId}, Clip Content: {ClipId}", parentContent.Id, created?.Id);
    }

    private ContentModel BuildClipContentModel(ContentModel sourceContent, ClipDefinition definition, string transcriptBody, int clipIndex)
    {
        var clipSummary = string.IsNullOrWhiteSpace(definition.Summary)
            ? $"Clip covering {FormatTimestamp(definition.Start)} to {FormatTimestamp(definition.End)}"
            : definition.Summary;

        var autoTags = _tags?.Where(t => this.Options.ApplyTags.Contains(t.Code));
        var tags = autoTags != null ? sourceContent.Tags.AppendRange(autoTags.Select(at => new ContentTagModel(at.Id, at.Code, at.Name))) : sourceContent.Tags;

        // Calculate clip time = parent content publish time + clip start offset (UTC for storage)
        var clipTimeUtc = sourceContent.PublishedOn?.Add(definition.Start);
        // For display in headline, convert to local timezone
        var clipTimeLocal = clipTimeUtc?.ToTimeZone(this.Options.TimeZone);
        var timePrefix = clipTimeLocal?.ToString("HH:mm");
        var clipTitle = FormatClipTitle(definition.Title);
        var categoryLabel = FormatClipCategory(definition.Category);
        var headlineCore = string.IsNullOrEmpty(timePrefix) ? clipTitle : $"{timePrefix} - {clipTitle}";
        var headline = string.IsNullOrEmpty(categoryLabel) ? headlineCore : $"[{categoryLabel}] {headlineCore}";

        return new ContentModel
        {
            ContentType = sourceContent.ContentType,
            SourceId = sourceContent.SourceId,
            Source = sourceContent.Source,
            OtherSource = sourceContent.OtherSource,
            SeriesId = sourceContent.SeriesId,
            Series = sourceContent.Series,
            MediaTypeId = sourceContent.MediaTypeId,
            LicenseId = sourceContent.LicenseId,
            OwnerId = sourceContent.OwnerId,
            ContributorId = sourceContent.ContributorId,
            Contributor = sourceContent.Contributor,
            Byline = sourceContent.Byline,
            Status = ContentStatus.Draft,
            Uid = BaseService.GetContentHash(sourceContent.Source?.Code ?? "AutoClipper", $"{sourceContent.Uid}-clip-{clipIndex}", sourceContent.PublishedOn),
            Headline = headline,
            Summary = $"[AutoClipper:{definition.Category}]\n{clipSummary}",
            Body = transcriptBody,
            SourceUrl = sourceContent.SourceUrl,
            PublishedOn = clipTimeUtc ?? sourceContent.PublishedOn,
            PostedOn = DateTime.UtcNow,
            Tags = tags,
            Topics = sourceContent.Topics,
            Actions = sourceContent.Actions,
            Labels = sourceContent.Labels,
            IsHidden = false
        };
    }

    private static void CleanupLocalFiles(IEnumerable<string> files)
    {
        CleanupS3Files(files.Where(f => !string.IsNullOrWhiteSpace(f)).ToArray());
    }

    private static void CleanupTemporaryFiles(bool isSyncedToS3, params string[] files)
    {
        if (!isSyncedToS3) return;
        CleanupS3Files(files);
    }

    /// <summary>
    /// Format the transcript to include newlines.
    /// When speaker information is available (from Video Indexer), includes speaker prefix.
    /// Azure Speech transcripts have no speaker info and will output plain text.
    /// </summary>
    /// <param name="segments">Transcript segments with optional speaker information.</param>
    /// <returns>Formatted transcript string.</returns>
    private static string BuildTranscriptDocument(IReadOnlyList<TimestampedTranscript> segments)
    {
        if (segments == null || segments.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment.Text)) continue;

            // Add speaker prefix if available (Video Indexer provides this)
            if (!string.IsNullOrWhiteSpace(segment.SpeakerName))
            {
                sb.Append($"{segment.SpeakerName}: ");
            }
            else if (segment.SpeakerId.HasValue)
            {
                sb.Append($"speaker{segment.SpeakerId}: ");
            }

            sb.AppendLine(segment.Text.Trim());
            sb.AppendLine();
        }

        return sb.ToString().Trim();
    }

    private static readonly Regex CamelCaseBoundaryRegex = new("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.Compiled);

    private static string FormatClipTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Clip";
        var normalized = title.Trim();
        normalized = normalized.Replace('_', ' ').Replace('-', ' ');
        normalized = CamelCaseBoundaryRegex.Replace(normalized, " ");
        normalized = Regex.Replace(normalized, "\\s+", " ").Trim();
        return normalized;
    }

    private static string FormatClipCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return string.Empty;
        return Regex.Replace(category.Trim(), "\\s+", " ");
    }

    private static string FormatTimestamp(TimeSpan value)
    {
        var hours = (int)Math.Floor(value.TotalHours);
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}.{3:000}", hours, value.Minutes, value.Seconds, value.Milliseconds);
    }

    /// <summary>
    /// Update the work order (if it exists) with the specified 'status'.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="status"></param>
    /// <returns>Whether a work order exists or is not required.</returns>
    private async Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> UpdateWorkOrderAsync(ClipRequestModel request, WorkOrderStatus status, Exception? reason = null)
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
    #endregion
}
