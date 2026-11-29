using System.Collections.Concurrent;
using System.Net;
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
using TNO.Entities;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.Managers;
using TNO.Services.Notification.Config;
using TNO.Services.Notification.Models;
using TNO.Services.Notification.Validation;
using TNO.TemplateEngine;
using TNO.TemplateEngine.Config;

namespace TNO.Services.Notification;

/// <summary>
/// NotificationManager class, provides a Kafka Consumer service which imports audio from all active topics.
/// </summary>
public class NotificationManager : ServiceManager<NotificationOptions>, IServiceHealth
{
    #region Variables
    private CancellationTokenSource? _cancelToken;
    private Task? _consumer;
    private readonly TaskStatus[] _notRunning = new TaskStatus[] { TaskStatus.Canceled, TaskStatus.Faulted, TaskStatus.RanToCompletion };
    private int _retries = 0;
    private readonly JsonSerializerOptions _serializationOptions;
    private readonly ClaimsPrincipal _user;
    private readonly TimeProvider _time;
    private readonly object _healthLock = new();
    private long? _failedSince;
    private readonly SemaphoreSlim _sendLimit;
    private readonly ConcurrentDictionary<int, long> _filterErrorEmails = new();
    private static readonly TimeSpan _filterErrorEmailInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// One email to hand to CHES: who it goes to, its subject, and the subscriber it is for
    /// (null when the request named its own recipients).
    /// </summary>
    private sealed record NotificationEmail(
        IReadOnlyList<EmailContextModel> Contexts,
        string Subject,
        API.Areas.Services.Models.Notification.UserModel? Subscriber)
    {
        public string Emails => String.Join(", ", this.Contexts.Select(c => String.Join(", ", c.To)));
    }
    #endregion

    #region Properties
    /// <summary>
    /// get - Kafka Consumer.
    /// </summary>
    protected IKafkaListener<string, NotificationRequestModel> Listener { get; }

    /// <summary>
    /// get - Razor report template engine.
    /// </summary>
    protected INotificationEngine NotificationEngine { get; }

    /// <summary>
    /// get - Template options.
    /// </summary>
    protected TemplateOptions TemplateOptions { get; }

    /// <summary>
    /// get - Notification validator.
    /// </summary>
    protected INotificationValidator NotificationValidator { get; }

    /// <summary>
    /// get - The reason this worker must be replaced, or null while it is healthy.
    /// A failed service resumes on its own after 'RetryAfterCriticalFailureDelayMS'.  It is only
    /// unhealthy when it is still failed after that should have happened, or straight away when
    /// 'AutoRestartAfterCriticalFailure' is off, because nothing else will bring it back.
    /// </summary>
    public string? HealthFailureReason
    {
        get
        {
            lock (_healthLock)
            {
                if (this.State.Status != ServiceStatus.Failed)
                {
                    _failedSince = null;
                    return null;
                }

                _failedSince ??= _time.GetTimestamp();
                var failedFor = _time.GetElapsedTime(_failedSince.Value);
                var allowed = this.Options.AutoRestartAfterCriticalFailure
                    ? TimeSpan.FromMilliseconds((double)this.Options.RetryAfterCriticalFailureDelayMS + (2d * this.Options.DefaultDelayMS))
                    : TimeSpan.Zero;
                return failedFor > allowed
                    ? $"The service has been in the '{ServiceStatus.Failed}' state for {(int)failedFor.TotalSeconds} seconds and is not consuming notifications."
                    : null;
            }
        }
    }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a NotificationManager object, initializes with specified parameters.
    /// </summary>
    /// <param name="listener"></param>
    /// <param name="api"></param>
    /// <param name="user"></param>
    /// <param name="notificationEngine"></param>
    /// <param name="chesService"></param>
    /// <param name="chesOptions"></param>
    /// <param name="serializationOptions"></param>
    /// <param name="notificationOptions"></param>
    /// <param name="reportingOptions"></param>
    /// <param name="notificationValidator"></param>
    /// <param name="logger"></param>
    /// <param name="timeProvider">Optional monotonic clock used to time a failed state.</param>
    public NotificationManager(
        IKafkaListener<string, NotificationRequestModel> listener,
        IApiService api,
        ClaimsPrincipal user,
        INotificationEngine notificationEngine,
        IChesService chesService,
        IOptions<ChesOptions> chesOptions,
        IOptions<JsonSerializerOptions> serializationOptions,
        IOptions<NotificationOptions> notificationOptions,
        IOptions<TemplateOptions> reportingOptions,
        INotificationValidator notificationValidator,
        ILogger<NotificationManager> logger,
        TimeProvider? timeProvider = null)
        : base(api, chesService, chesOptions, notificationOptions, logger)
    {
        _user = user;
        _time = timeProvider ?? TimeProvider.System;
        _sendLimit = new SemaphoreSlim(Math.Max(1, this.Options.MaxConcurrentSends));
        this.NotificationEngine = notificationEngine;
        this.TemplateOptions = reportingOptions.Value;
        _serializationOptions = serializationOptions.Value;
        this.NotificationValidator = notificationValidator as NotificationValidator ?? throw new ArgumentException("NotificationValidator must be of the correct type");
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
            await RunOnceAsync();

            // The delay ensures we don't have a run away thread.
            this.Logger.LogDebug("Service sleeping for {delay} ms", delay);
            await Task.Delay(delay);
        }
    }

    /// <summary>
    /// Act on the current state of the service: stop when asked to, recover from a critical failure,
    /// and otherwise make sure the Kafka consumer is running.
    /// </summary>
    /// <returns></returns>
    protected async Task RunOnceAsync()
    {
        if (this.State.Status == ServiceStatus.RequestSleep || this.State.Status == ServiceStatus.RequestPause || this.State.Status == ServiceStatus.RequestFailed)
        {
            // An API request or failures have requested the service to stop.
            this.Logger.LogInformation("The service is stopping: '{Status}'", this.State.Status);
            this.State.Stop();

            // The service is stopping or has stopped, consume should stop too.
            this.Listener.Stop();

            // Start timing a failed state now rather than when it is next asked about.
            _ = this.HealthFailureReason;
        }
        else if (this.State.Status == ServiceStatus.Failed)
        {
            this.Logger.LogInformation("The service has failed: '{Status}'", this.State.Status);
            _ = this.HealthFailureReason;
            if (this.Options.AutoRestartAfterCriticalFailure)
            {
                // Recover after a delay so that the service does not remain failed indefinitely.
                // The consumer subscribes again the next time through the loop.
                await Task.Delay(this.Options.RetryAfterCriticalFailureDelayMS);
                this.State.Resume();
                this.Logger.LogInformation("The service is resuming after a critical failure");
            }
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
    /// the notification and update the content record accordingly.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    protected async Task HandleMessageAsync(ConsumeResult<string, NotificationRequestModel> result)
    {
        try
        {
            // The service has stopped, so to should consuming messages.
            if (this.State.Status != ServiceStatus.Running)
            {
                this.Listener.Stop();
                this.State.Stop();
            }
            else
            {
                await ProcessNotificationAsync(result);

                // Inform Kafka this message is completed.
                this.Listener.Commit(result);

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
        finally
        {
            if (State.Status == ServiceStatus.Running) Listener.Resume();
        }
    }

    /// <summary>
    /// Process the notification request.
    /// There are two types of notification requests.
    /// 1) A specific notification has been requested to be sent out
    /// 2) All notifications will be validated to determine if they should be sent out for the specific content.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    private async Task ProcessNotificationAsync(ConsumeResult<string, NotificationRequestModel> result)
    {
        var request = result.Message.Value;
        if (request.Destination.HasFlag(NotificationDestination.NotificationService) && (request.LiveKeywordAlertId.HasValue || request.LiveKeywordAlert != null))
        {
            if (request.IsPreview)
            {
                await ProcessLiveKeywordAlertTestAsync(request);
                return;
            }
            await ProcessLiveKeywordAlertAsync(request);
            return;
        }

        if (request.Destination.HasFlag(NotificationDestination.NotificationService))
        {
            // A request this service sent back to Kafka because emails failed carries its retry state.
            var retry = request.NotificationId.HasValue && request.ContentId.HasValue ? NotificationRetryModel.From((object?)request.Data) : null;
            if (retry != null) await WaitToRetryAsync(request, retry);

            if (request.ContentId.HasValue)
            {
                var content = await this.Api.FindContentByIdAsync(request.ContentId.Value, true);
                if (content != null)
                {
                    this.Logger.LogInformation("Notification requested.  Content ID: {contentId}", content.Id);
                    await this.NotificationValidator.InitializeContentAsync(content);
                    // If the request specified a notification then use it, otherwise test all notifications.
                    if (request.NotificationId.HasValue)
                    {
                        var notification = await this.Api.GetNotificationAsync(request.NotificationId.Value);
                        if (notification != null && notification.IsEnabled)
                        {
                            this.NotificationValidator.InitializeNotification(notification);
                            if (request.IgnoreValidation || await ConfirmSendAsync(notification, content))
                                await SendNotificationAsync(request, notification, content, retry);
                            else
                                this.Logger.LogInformation("Notification not sent.  Notification: {notification}, Content ID: {contentId}", notification.Id, content.Id);
                        }
                        else
                            this.Logger.LogDebug("Notification does not exist or is disabled.  Notification: {notification}", request.NotificationId);
                    }
                    else
                    {
                        // Only fetch notifications that are configured to alert on index.
                        var notifications = await this.Api.FindNotificationsAsync(new TNO.Models.Filters.NotificationFilter()
                        {
                            AlertOnIndex = true,
                            IsEnabled = true,
                        });
                        foreach (var notification in notifications)
                        {
                            this.NotificationValidator.InitializeNotification(notification);
                            if (request.IgnoreValidation || await ConfirmSendAsync(notification, content))
                                await SendNotificationAsync(request, notification, content);
                            else
                                this.Logger.LogDebug("Notification not sent.  Notification: {notification}, Content ID: {contentId}", notification.Id, content.Id);
                        }
                    }

                    await ResetAlertAsync(content);
                }
                else
                {
                    // Identify requests for notification for content that does not exist.
                    this.Logger.LogWarning("Content does not exist for this message. Key: {Key}, Content ID: {ContentId}", result.Message.Key, request.ContentId);
                }
            }
            else if (request.NotificationId.HasValue)
            {
                // A notification with no content will execute its filter to find content.
                // It will only return content posted on after the prior instance.
                var notification = await this.Api.GetNotificationAsync(request.NotificationId.Value);
                if (notification != null && await this.Api.IsLiveKeywordNotificationAsync(notification.Id))
                {
                    // A live keyword group's notification is only sent for its live alerts, never for content.
                    this.Logger.LogDebug("Notification belongs to a live keyword group and has no content filter.  Notification: {notification}", notification.Id);
                }
                else if (notification != null)
                {
                    if (notification.IsEnabled)
                    {
                        // Fetch content.
                        var results = await this.Api.FindContentForNotificationIdAsync(request.NotificationId.Value, request.RequestorId);
                        if (results != null && results.Hits.Hits.Any() == true)
                        {
                            foreach (var content in results.Hits.Hits.Select(h => h.Source).Where(c => c != null))
                            {
                                this.NotificationValidator.Initialize(notification, content);
                                if (request.IgnoreValidation || await ConfirmSendAsync(notification, content))
                                    await SendNotificationAsync(request, notification, content);

                                await ResetAlertAsync(content);
                            }
                        }
                        else
                            this.Logger.LogDebug("Notifications not sent.  No content found.  Notification: {notification}", notification.Id);
                    }
                    else
                        this.Logger.LogDebug("Notification is disabled.  Notification: {notification}", notification.Id);
                }
                else
                    this.Logger.LogDebug("Notification does not exist.  Notification: {notification}", request.NotificationId);
            }
        }
    }

    /// <summary>
    /// Send the notification of a live keyword group for a live keyword alert.
    /// It is sent once per alert (the API creates at most one alert per group and event) to the
    /// notification's subscribers, and is not sent once the event has ended: it asks them to listen live.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    /// <summary>
    /// Send a test email of a live keyword group's notification only to the addresses in 'To', for one of the
    /// group's alerts or sample data. It is sent even when the event has ended or the group is off, never to the
    /// group's subscribers, and no notification instance is recorded.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    private async Task ProcessLiveKeywordAlertTestAsync(NotificationRequestModel request)
    {
        if (String.IsNullOrWhiteSpace(request.To))
        {
            this.Logger.LogWarning("Live keyword alert test not sent, it has no 'To' address.  Notification: {notificationId}", request.NotificationId);
            return;
        }

        var alert = request.LiveKeywordAlert
            ?? (request.LiveKeywordAlertId.HasValue ? await this.Api.GetLiveKeywordAlertAsync(request.LiveKeywordAlertId.Value) : null);
        if (alert == null)
        {
            this.Logger.LogWarning("Live keyword alert test not sent, the alert does not exist.  Alert: {alertId}", request.LiveKeywordAlertId);
            return;
        }

        var notificationId = request.NotificationId ?? alert.NotificationId;
        var notification = await this.Api.GetNotificationAsync(notificationId);
        if (notification == null || notification.Template == null)
        {
            this.Logger.LogWarning("Live keyword alert test not sent, the notification does not exist.  Notification: {notificationId}", notificationId);
            return;
        }

        await HandleChesEmailOverrideAsync(request);

        var subject = (await this.NotificationEngine.GenerateLiveAlertAsync(notification, alert, false, true)).Trim();
        var body = await this.NotificationEngine.GenerateLiveAlertAsync(notification, alert, true, true);
        var to = request.To.Split(",").Select(v => v.Trim()).Where(v => v.Length > 0);
        var contexts = new List<EmailContextModel> { new(to, new Dictionary<string, object>(), DateTime.Now) { Tag = notification.Name } };
        var merge = new EmailMergeModel(this.ChesOptions.From, contexts, subject, body)
        {
            Encoding = EmailEncodings.Utf8,
            BodyType = EmailBodyTypes.Html,
            Priority = EmailPriorities.Normal,
        };
        try
        {
            await this.Ches.SendEmailAsync(merge);
            this.Logger.LogInformation("Live keyword alert test sent to CHES.  Notification: {notificationId}, Recipients: {count}", notification.Id, to.Count());
        }
        catch (Exception ex)
        {
            // A test is not retried; the person who asked for it can send it again.
            this.Logger.LogError(ex, "Failed to send live keyword alert test.  Notification: {notificationId}, Recipients: {count}", notification.Id, to.Count());
        }
    }

    private async Task ProcessLiveKeywordAlertAsync(NotificationRequestModel request)
    {
        var retry = NotificationRetryModel.From((object?)request.Data);
        if (retry != null) await WaitToRetryAsync(request, retry);

        var alert = await this.Api.GetLiveKeywordAlertAsync(request.LiveKeywordAlertId!.Value);
        if (alert == null)
        {
            this.Logger.LogWarning("Live keyword alert does not exist.  Alert: {alertId}", request.LiveKeywordAlertId);
            return;
        }
        if (alert.LiveEventStatus != LiveEventStatus.Live
            && (alert.LiveEventEndedOn == null || DateTime.UtcNow - alert.LiveEventEndedOn.Value > TimeSpan.FromMinutes(this.Options.LiveAlertGraceMinutes)))
        {
            this.Logger.LogInformation("Live keyword alert not sent, the event has ended.  Alert: {alertId}, Event: {eventId}", alert.Id, alert.LiveEventId);
            return;
        }

        var notification = await this.Api.GetNotificationAsync(alert.NotificationId);
        if (notification == null || !notification.IsEnabled || notification.Template == null)
        {
            this.Logger.LogInformation("Live keyword alert not sent, the notification does not exist or is disabled.  Alert: {alertId}, Notification: {notificationId}", alert.Id, alert.NotificationId);
            return;
        }

        await HandleChesEmailOverrideAsync(request);

        var subscribers = await GetNotificationSubscribersAsync(notification, null);
        if (retry != null) subscribers = subscribers.Where(s => retry.UserIds.Contains(s.Id)).ToArray();

        var subject = (await this.NotificationEngine.GenerateLiveAlertAsync(notification, alert, false, request.IsPreview)).Trim();
        var body = await this.NotificationEngine.GenerateLiveAlertAsync(notification, alert, true, request.IsPreview);
        var now = DateTime.Now;
        var emails = subscribers
            .Select(user => new NotificationEmail(
                new List<EmailContextModel>
                {
                    new(new[] { user.GetEmail() }, new Dictionary<string, object>()
                    {
                        { "id", user.Id },
                        { "firstName", user.FirstName ?? "" },
                        { "lastName", user.LastName ?? "" },
                    }, now) { Tag = notification.Name },
                },
                subject,
                user))
            .Where(e => e.Contexts.Any(c => c.To.Any(t => !String.IsNullOrWhiteSpace(t))))
            .ToArray();

        var failed = new List<(NotificationEmail Email, Exception Error)>();
        foreach (var email in emails)
        {
            var merge = new EmailMergeModel(this.ChesOptions.From, email.Contexts, email.Subject, body)
            {
                Encoding = EmailEncodings.Utf8,
                BodyType = EmailBodyTypes.Html,
                Priority = EmailPriorities.Normal,
            };
            try
            {
                var response = await this.Ches.SendEmailAsync(merge);
                this.Logger.LogInformation("Live keyword alert sent to CHES.  Alert: {alertId}, Notification: {notificationId}, Subscriber: {userId}, Recipients: {count}", alert.Id, notification.Id, email.Subscriber?.Id, email.Contexts.Sum(c => c.To.Count()));
                if (!request.IsPreview) await SaveLiveAlertInstanceAsync(notification, alert, email, body, NotificationStatus.Accepted, response);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to send live keyword alert.  Alert: {alertId}, Subscriber: {userId}, Recipients: {count}", alert.Id, email.Subscriber?.Id, email.Contexts.Sum(c => c.To.Count()));
                failed.Add((email, ex));
            }
        }
        if (failed.Count == 0 || request.IsPreview) return;

        var failureCount = retry?.FailureCount ?? 0;
        if (this.Options.ResendOnFailure && failureCount < this.Options.ResendAttemptLimit)
        {
            await this.Api.SendMessageAsync(new NotificationRequestModel()
            {
                Destination = NotificationDestination.NotificationService,
                LiveKeywordAlertId = alert.Id,
                Data = new NotificationRetryModel()
                {
                    FailureCount = failureCount + 1,
                    UserIds = failed.Where(f => f.Email.Subscriber != null).Select(f => f.Email.Subscriber!.Id).ToArray(),
                    RetryAfter = DateTime.UtcNow.AddMilliseconds(Math.Max(0, this.Options.ResendDelayMS)),
                }.ToData(),
            });
            return;
        }
        foreach (var (email, error) in failed)
            await SaveLiveAlertInstanceAsync(notification, alert, email, body, NotificationStatus.Failed, error.Data["error"] ?? new { message = error.GetAllMessages() });
    }

    /// <summary>
    /// Record the outcome of a live keyword alert email as a notification instance.
    /// </summary>
    private async Task SaveLiveAlertInstanceAsync(
        API.Areas.Services.Models.Notification.NotificationModel notification,
        TNO.API.Models.Live.LiveKeywordAlertModel alert,
        NotificationEmail email,
        string body,
        NotificationStatus status,
        object? response)
    {
        try
        {
            var instance = new NotificationInstance(notification.Id, null, notification.OwnerId)
            {
                LiveKeywordAlertId = alert.Id,
                Status = status,
                SentOn = status == NotificationStatus.Accepted ? DateTime.UtcNow : null,
                Response = JsonSerializer.SerializeToDocument(response, _serializationOptions),
                Subject = email.Subject,
                Body = body,
            };
            await this.Api.AddNotificationInstanceAsync(new API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel(instance, _serializationOptions));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to record the live keyword alert instance.  Alert: {alertId}, Status: {status}", alert.Id, status);
        }
    }

    /// <summary>
    /// The alert has been sent, remove the flag from the content so that future alerts can be sent.
    /// </summary>
    /// <param name="content"></param>
    private async Task ResetAlertAsync(API.Areas.Services.Models.Content.ContentModel content)
    {
        // The alert has been sent, remove the flag from the content so that future alerts can be sent.
        var alert = content.Actions.FirstOrDefault(a => a.Id == this.Options.AlertId);
        if (alert != null && alert.Value == "true")
        {
            alert.Value = "false";
            await this.Api.UpdateContentActionAsync(alert);
        }
    }

    /// <summary>
    /// Get all the subscribers for the specified 'notification' and 'content'.
    /// </summary>
    /// <param name="notification"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    private async Task<IEnumerable<API.Areas.Services.Models.Notification.UserModel>> GetNotificationSubscribersAsync(API.Areas.Services.Models.Notification.NotificationModel notification, API.Areas.Services.Models.Content.ContentModel? content)
    {
        // Get all the subscribers for this notification.
        // Expand any distribution lists.
        var subscribers = new List<API.Areas.Services.Models.Notification.UserModel>();
        subscribers.AddRange(await notification.Subscribers.Where(s => s.IsSubscribed).SelectManyAsync(async subscriber =>
        {
            if (subscriber.User == null) return Array.Empty<API.Areas.Services.Models.Notification.UserModel>();

            if (subscriber.User.AccountType == UserAccountType.Distribution)
            {
                var users = await this.Api.GetDistributionListAsync(subscriber.UserId);
                var filteredUsers = users.Where(u => !u.IsVacationMode());

                return filteredUsers.Select(u => new API.Areas.Services.Models.Notification.UserModel(u));
            }
            else
            {
                return !subscriber.User.IsVacationMode()
                    ? new[] { subscriber.User }
                    : Array.Empty<API.Areas.Services.Models.Notification.UserModel>();
            }
        }));

        // Add any users who are subscribed to the content.
        // Users can subscriber to content by asking for a transcript.
        if (content != null)
            subscribers.AddRange(content.UserNotifications.Where(cun => cun.User != null && cun.IsSubscribed && cun.User.AccountType != UserAccountType.Distribution && !cun.User.IsVacationMode())
            .Select(cun => new API.Areas.Services.Models.Notification.UserModel(cun.User!)));

        // Remove duplicate subscribers.  This can occur if a user is both subscribed to the content and the notification.
        return subscribers.GroupBy(s => s.Id).Select(s => s.First());
    }

    /// <summary>
    /// Determine whether the 'notification' should be sent for the 'content'.
    /// A notification whose own search Elasticsearch rejects is skipped rather than failing the
    /// request: the error belongs to that one notification, and treating it as a service failure
    /// stops every other notification for the content and, after enough of them, the service.
    /// </summary>
    /// <param name="notification"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    private async Task<bool> ConfirmSendAsync(
        API.Areas.Services.Models.Notification.NotificationModel notification,
        API.Areas.Services.Models.Content.ContentModel content)
    {
        try
        {
            return await this.NotificationValidator.ConfirmSendAsync();
        }
        catch (HttpClientRequestException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            this.Logger.LogError(ex, "Notification filter is invalid, the notification was skipped.  Notification: {notificationId} '{name}', Content ID: {contentId}", notification.Id, notification.Name, content.Id);

            // Every content item is tested against the notification, only report it occasionally.
            var now = _time.GetTimestamp();
            var report = !_filterErrorEmails.TryGetValue(notification.Id, out var last) || _time.GetElapsedTime(last, now) >= _filterErrorEmailInterval;
            if (report)
            {
                _filterErrorEmails[notification.Id] = now;
                await this.SendErrorEmailAsync($"Notification filter is invalid - {notification.Id}:{notification.Name}", ex,
                    $"Notification {notification.Id} '{notification.Name}' is skipped for all content until its filter is corrected.");
            }
            return false;
        }
    }

    /// <summary>
    /// Wait until a request that was sent back to Kafka is due to be tried again.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="retry"></param>
    /// <returns></returns>
    private async Task WaitToRetryAsync(NotificationRequestModel request, NotificationRetryModel retry)
    {
        this.Logger.LogInformation("Retrying notification after failure.  Notification: {notificationId}, Content ID: {contentId}, Attempt: {attempt} of {limit}",
            request.NotificationId, request.ContentId, retry.FailureCount, this.Options.ResendAttemptLimit);

        if (!retry.RetryAfter.HasValue) return;

        // Never wait longer than configured, whatever clock wrote the request.
        var limit = TimeSpan.FromMilliseconds(Math.Max(0, this.Options.ResendDelayMS));
        var wait = retry.RetryAfter.Value.ToUniversalTime() - DateTime.UtcNow;
        if (wait > limit) wait = limit;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
    }

    /// <summary>
    /// Send the notification for the content to each subscriber.
    /// Every email is handed to CHES before this returns, so the request is only complete once the
    /// outcome of each one is known.  Emails that failed are sent back to Kafka to be tried again.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="notification"></param>
    /// <param name="content"></param>
    /// <param name="retry">The retry state when this request is a retry, which limits it to the subscribers that failed.</param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    private async Task SendNotificationAsync(
        NotificationRequestModel request,
        API.Areas.Services.Models.Notification.NotificationModel notification,
        API.Areas.Services.Models.Content.ContentModel content,
        NotificationRetryModel? retry = null)
    {
        await HandleChesEmailOverrideAsync(request);

        var subscribers = await GetNotificationSubscribersAsync(notification, content);

        var body = await GenerateNotificationBodyAsync(notification, content, this.Options.UploadPath, request.IsPreview);
        var emails = new List<NotificationEmail>();
        if (!String.IsNullOrWhiteSpace(request.To))
        {
            // When a notification request has specified 'To' it means only send it to the emails in that property.
            var requestTo = request.To.Split(",").Select(v => v.Trim());
            var contexts = new List<EmailContextModel> { new(requestTo, new Dictionary<string, object>(), DateTime.Now) };
            var subject = await GenerateNotificationSubjectAsync(notification, content, request.IsPreview, false);
            emails.Add(new NotificationEmail(contexts, subject, null));
        }
        else
        {
            // A retry is only for the subscribers whose email failed.
            if (retry != null) subscribers = subscribers.Where(s => retry.UserIds.Contains(s.Id)).ToArray();

            foreach (var subscriber in subscribers)
            {
                var contexts = new List<EmailContextModel>();
                contexts.AddRange(this.NotificationValidator.GetSubscriberEmails(new List<API.Areas.Services.Models.Notification.UserModel>() { subscriber }));

                // There are no subscribers, or a notification has been sent for this content to all the subscribers.
                if (!contexts.Any())
                {
                    this.Logger.LogInformation("Notification is not sent because user {subscriberName} has already received this content. Notification: {notificationId}",
                                                subscriber.DisplayName, notification.Id);
                    continue;
                }
                var subject = await GenerateNotificationSubjectAsync(notification, content, request.IsPreview, subscriber.EnableReportSentiment());
                emails.Add(new NotificationEmail(contexts, subject, subscriber));

                // Add the subscriber to the notification validator so that they don't receive more than one email for a specific content item.
                this.NotificationValidator.AddUsers(new[] { subscriber });
            }
        }

        var errors = await Task.WhenAll(emails.Select(email => SendEmailAsync(email, body, request, notification, content)));
        var failed = emails.Zip(errors, (email, error) => (Email: email, Error: error))
            .Where(r => r.Error != null)
            .Select(r => (r.Email, Error: r.Error!))
            .ToArray();
        if (failed.Length == 0 || request.IsPreview) return;

        // Try again later rather than give up, a failure to reach CHES is usually brief.
        var failureCount = retry?.FailureCount ?? 0;
        if (this.Options.ResendOnFailure && failureCount < this.Options.ResendAttemptLimit)
        {
            try
            {
                var resend = new NotificationRequestModel()
                {
                    Destination = NotificationDestination.NotificationService,
                    NotificationId = notification.Id,
                    ContentId = content.Id,
                    RequestorId = request.RequestorId,
                    AssignedId = request.AssignedId,
                    To = request.To,
                    // This content has already been confirmed, and the emails that were sent have
                    // since recorded an instance that the resend rule would reject.
                    IgnoreValidation = true,
                    Data = new NotificationRetryModel()
                    {
                        FailureCount = failureCount + 1,
                        UserIds = failed.Where(f => f.Email.Subscriber != null).Select(f => f.Email.Subscriber!.Id).ToArray(),
                        RetryAfter = DateTime.UtcNow.AddMilliseconds(Math.Max(0, this.Options.ResendDelayMS)),
                    }.ToData(),
                };
                await this.Api.SendMessageAsync(resend);
                this.Logger.LogWarning("Notification will be tried again for {count} email(s) that failed.  Notification: {notificationId}, Content ID: {contentId}, Attempt: {attempt} of {limit}",
                    failed.Length, notification.Id, content.Id, failureCount + 1, this.Options.ResendAttemptLimit);
                return;
            }
            catch (Exception ex)
            {
                // The failure must not be lost, record it instead.
                this.Logger.LogError(ex, "Failed to send the notification back to Kafka to be tried again.  Notification: {notificationId}, Content ID: {contentId}", notification.Id, content.Id);
            }
        }
        else
        {
            this.Logger.LogError("Notification failed for {count} email(s) and will not be tried again.  Notification: {notificationId}, Content ID: {contentId}, Attempts: {attempts}",
                failed.Length, notification.Id, content.Id, failureCount + 1);
        }

        foreach (var (email, error) in failed)
        {
            var response = error.Data["error"] ?? new { message = error.GetAllMessages() };
            await SaveNotificationInstanceAsync(request, notification, content, email, body, NotificationStatus.Failed, response);
        }
    }

    /// <summary>
    /// Send an email merge to CHES and record that it was accepted.
    /// This never throws: one email that cannot be sent must not stop the others, and the
    /// caller decides what happens to the ones that failed.
    /// </summary>
    /// <param name="email"></param>
    /// <param name="body"></param>
    /// <param name="request"></param>
    /// <param name="notification"></param>
    /// <param name="content"></param>
    /// <returns>The reason the email was not sent, or null when CHES accepted it.</returns>
    private async Task<Exception?> SendEmailAsync(
        NotificationEmail email,
        string body,
        NotificationRequestModel request,
        API.Areas.Services.Models.Notification.NotificationModel notification,
        API.Areas.Services.Models.Content.ContentModel content)
    {
        // Limit how many emails are in flight, a notification can have hundreds of subscribers.
        await _sendLimit.WaitAsync();
        try
        {
            var merge = new EmailMergeModel(this.ChesOptions.From, email.Contexts, email.Subject, body)
            {
                // TODO: Extract values from notification settings.
                Encoding = EmailEncodings.Utf8,
                BodyType = EmailBodyTypes.Html,
                Priority = EmailPriorities.Normal,
            };

            EmailResponseModel response;
            try
            {
                response = await this.Ches.SendEmailAsync(merge);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to send email.  Notification: {notificationId}, Content ID: {contentId}, Emails: {emails}", notification.Id, content.Id, email.Emails);
                return ex;
            }

            this.Logger.LogInformation("Notification sent to CHES. Notification: {notificationId}, Content ID: {contentId}, Subscriber: {subscriber}, Emails: {emails}",
                notification.Id, content.Id, email.Subscriber?.DisplayName, email.Emails);

            if (!request.IsPreview)
                await SaveNotificationInstanceAsync(request, notification, content, email, body, NotificationStatus.Accepted, response);
            return null;
        }
        finally
        {
            _sendLimit.Release();
        }
    }

    /// <summary>
    /// Record the outcome of an email as a notification instance.
    /// A failure to record it is logged rather than thrown: the email has already been dealt with
    /// and sending it again because the record failed would duplicate it.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="notification"></param>
    /// <param name="content"></param>
    /// <param name="email"></param>
    /// <param name="body"></param>
    /// <param name="status"></param>
    /// <param name="response">The CHES response, or the error when the email failed.</param>
    /// <returns></returns>
    private async Task SaveNotificationInstanceAsync(
        NotificationRequestModel request,
        API.Areas.Services.Models.Notification.NotificationModel notification,
        API.Areas.Services.Models.Content.ContentModel content,
        NotificationEmail email,
        string body,
        NotificationStatus status,
        object? response)
    {
        try
        {
            var instance = new NotificationInstance(notification.Id, content.Id)
            {
                Status = status,
                SentOn = status == NotificationStatus.Accepted ? DateTime.UtcNow : null,
                OwnerId = request.RequestorId ?? notification.OwnerId,
                Response = JsonSerializer.SerializeToDocument(response, _serializationOptions),
                Subject = email.Subject,
                Body = body,
            };
            await this.Api.AddNotificationInstanceAsync(new API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel(instance, _serializationOptions));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to record the notification instance.  Notification: {notificationId}, Content ID: {contentId}, Status: {status}, Emails: {emails}", notification.Id, content.Id, status, email.Emails);
        }
    }

    /// <summary>
    /// If CHES has been configured to send emails to the user we need to provide an appropriate user.
    /// </summary>
    /// <param name="request"></param>
    /// <exception cref="InvalidOperationException"></exception>
    private async Task HandleChesEmailOverrideAsync(NotificationRequestModel request)
    {
        // The requestor becomes the current user.
        var email = this.ChesOptions.OverrideTo ?? "";
        if (request.RequestorId.HasValue)
        {
            var user = await this.Api.GetUserAsync(request.RequestorId.Value);
            if (user != null) email = user.GetEmail();
        }
        var identity = _user.Identity as ClaimsIdentity ?? throw new ConfigurationException("CHES requires an active ClaimsPrincipal");
        identity.RemoveClaim(_user.FindFirst(ClaimTypes.Email));
        identity.AddClaim(new Claim(ClaimTypes.Email, email));
    }

    /// <summary>
    /// Generate the output of the notification with the Razor engine.
    /// </summary>
    /// <param name="notification"></param>
    /// <param name="content"></param>
    /// <param name="isPreview"></param>
    /// <returns></returns>
    private async Task<string> GenerateNotificationSubjectAsync(API.Areas.Services.Models.Notification.NotificationModel notification, API.Areas.Services.Models.Content.ContentModel content,
        bool isPreview = false, bool enableReportSentiment = false)
    {
        if (notification.Template == null) throw new InvalidOperationException("Notification template cannot be null.  Update endpoint model serialization.");

        return await this.NotificationEngine.GenerateNotificationSubjectAsync(notification, new TNO.TemplateEngine.Models.ContentModel(content), isPreview, enableReportSentiment);
    }

    /// <summary>
    /// Generate the output of the notification with the Razor engine.
    /// </summary>
    /// <param name="notification"></param>
    /// <param name="content"></param>
    /// <param name="uploadPath"></param>
    /// <param name="isPreview"></param>
    /// <returns></returns>
    private async Task<string> GenerateNotificationBodyAsync(
        API.Areas.Services.Models.Notification.NotificationModel notification,
        API.Areas.Services.Models.Content.ContentModel content,
        string? uploadPath = null,
        bool isPreview = false)
    {
        if (notification.Template == null) throw new InvalidOperationException("Notification template cannot be null.  Update endpoint model serialization.");

        return await this.NotificationEngine.GenerateNotificationBodyAsync(notification, new TNO.TemplateEngine.Models.ContentModel(content), uploadPath, isPreview);
    }
    #endregion
}
