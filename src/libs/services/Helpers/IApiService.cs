using System.Net.Http.Headers;
using TNO.Core.Http;

namespace TNO.Services;

/// <summary>
/// ReportLinkGrantModel record, the link grant the API issued for a report instance.
/// </summary>
/// <param name="Token">The token to place in the link. The API does not return it again.</param>
/// <param name="ExpiresOn">When the grant stops being valid (UTC).</param>
public sealed record ReportLinkGrantModel(string Token, DateTime ExpiresOn);

/// <summary>
/// IApiService interface, provides a way to interact with the API.
/// </summary>
public interface IApiService
{
    #region Properties
    /// <summary>
    /// get - HTTP client to make HTTP requests.
    /// </summary>
    IOpenIdConnectRequestClient OpenClient { get; }
    #endregion

    #region Helper Methods
    Task<T> HandleRequestFailure<T>(Func<Task<T>> callbackDelegate, bool ignoreError, T defaultResponse);

    /// <summary>
    /// Keep trying a request if the failure is caused by an optimistic concurrency error.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="callbackDelegate"></param>
    /// <returns></returns>
    Task<T> HandleConcurrencyAsync<T>(Func<Task<T>> callbackDelegate);
    #endregion

    #region Kafka
    /// <summary>
    /// Publish content to Kafka.
    /// </summary>
    /// <param name="topic"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.SourceContent>?> SendMessageAsync(string topic, TNO.Kafka.Models.SourceContent content);

    /// <summary>
    /// Publish notification request to Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.NotificationRequestModel>?> SendMessageAsync(TNO.Kafka.Models.NotificationRequestModel request);

    /// <summary>
    /// Publish report request to Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.ReportRequestModel>?> SendMessageAsync(TNO.Kafka.Models.ReportRequestModel request);

    /// <summary>
    /// Publish event schedule request to Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.EventScheduleRequestModel>?> SendMessageAsync(TNO.Kafka.Models.EventScheduleRequestModel request);

    /// <summary>
    /// Send indexing message to folder topic in Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.IndexRequestModel>?> SendMessageAsync(TNO.Kafka.Models.IndexRequestModel request);
    #endregion

    #region Lookups
    /// <summary>
    /// Make a request to the API to get the lookups.
    /// </summary>
    /// <returns></returns>
    public Task<API.Areas.Editor.Models.Lookup.LookupModel?> GetLookupsAsync();
    public Task<HttpResponseMessage> GetLookupsResponseAsync();
    public Task<HttpResponseMessage> GetLookupsResponseWithEtagAsync(string etag);
    #endregion

    #region Tags
    Task<HttpResponseMessage> GetTagsResponseWithEtagAsync(string etag);
    #endregion

    #region Sources
    /// <summary>
    /// Make a request to the API to fetch all sources.
    /// </summary>
    /// <returns></returns>
    public Task<IEnumerable<API.Areas.Services.Models.Ingest.SourceModel>?> GetSourcesAsync();
    public Task<HttpResponseMessage> GetSourcesResponseAsync();
    public Task<HttpResponseMessage> GetSourcesResponseWithEtagAsync(string etag);

    /// <summary>
    /// Make a request to the API to fetch the sources for the specified 'code'.
    /// </summary>
    /// <param name="code"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Ingest.SourceModel?> GetSourceForCodeAsync(string code);
    #endregion

    #region Connections
    /// <summary>
    /// Make a request to the API to get the connection for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Ingest.ConnectionModel?> GetConnectionAsync(int id);
    #endregion

    #region Data Locations
    /// <summary>
    /// Make a request to the API to get the data location for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.DataLocation.DataLocationModel?> GetDataLocationAsync(int id);

    /// <summary>
    /// Make a request to the API to get the data location for the specified 'name'.
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.DataLocation.DataLocationModel?> GetDataLocationAsync(string name);
    #endregion

    #region Ingests
    /// <summary>
    /// Make a request to the API to fetch the ingest for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Ingest.IngestModel?> GetIngestAsync(int id);

    /// <summary>
    /// Make a request to the API to fetch all ingests.
    /// </summary>
    /// <returns></returns>
    public Task<IEnumerable<API.Areas.Services.Models.Ingest.IngestModel>?> GetIngestsAsync();
    public Task<HttpResponseMessage> GetIngestsResponseAsync();
    public Task<HttpResponseMessage> GetIngestsResponseWithEtagAsync(string etag);

    /// <summary>
    /// Make a request to the API to fetch ingests for the specified ingest type.
    /// </summary>
    /// <param name="ingestType"></param>
    /// <returns></returns>
    public Task<IEnumerable<API.Areas.Services.Models.Ingest.IngestModel>> GetIngestsForIngestTypeAsync(string ingestType);

    /// <summary>
    /// Make a request to the API to fetch the ingest for the specified 'topic'.
    /// </summary>
    /// <param name="topic"></param>
    /// <returns></returns>
    public Task<IEnumerable<API.Areas.Services.Models.Ingest.IngestModel>> GetIngestsForTopicAsync(string topic);
    #endregion

    #region Ingest Schedules
    /// <summary>
    /// Delete the specified 'schedule' from the ingests.
    /// </summary>
    /// <param name="schedule"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Ingest.ScheduleModel?> DeleteIngestSchedule(API.Areas.Services.Models.Ingest.IngestScheduleModel schedule);
    #endregion

    #region Ingest
    /// <summary>
    /// Make a request to the API to update the ingest state.
    /// </summary>
    /// <param name="ingest"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Ingest.IngestModel?> UpdateIngestStateAsync(API.Areas.Services.Models.Ingest.IngestModel ingest);
    #endregion

    #region Contents
    /// <summary>
    /// Make a request to the API to find the content reference for the specified key.
    /// </summary>
    /// <param name="source"></param>
    /// <param name="uid"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.ContentReference.ContentReferenceModel?> FindContentReferenceAsync(string source, string uid);

    /// <summary>
    /// Make a request to the API to find a page of content references that match the filter.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    public Task<IEnumerable<API.Areas.Services.Models.ContentReference.ContentReferenceModel>> FindContentReferencesAsync(TNO.Models.Filters.ContentReferenceFilter filter);

    /// <summary>
    /// Make a request to the API to add the specified content reference.
    /// </summary>
    /// <param name="contentReference"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.ContentReference.ContentReferenceModel?> AddContentReferenceAsync(API.Areas.Services.Models.ContentReference.ContentReferenceModel contentReference);

    /// <summary>
    /// Make a request to the API to update the specified content reference.
    /// </summary>
    /// <param name="contentReference"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.ContentReference.ContentReferenceModel?> UpdateContentReferenceAsync(API.Areas.Services.Models.ContentReference.ContentReferenceModel contentReference);

    /// <summary>
    /// Make a request to the API to add the specified content.
    /// </summary>
    /// <param name="content"></param>
    /// <param name="requestorId">The user ID who is requesting the update.</param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Content.ContentModel?> AddContentAsync(API.Areas.Services.Models.Content.ContentModel content, int? requestorId = null);

    /// <summary>
    /// Make a request to the API to update the content for the specified ContentModel.
    /// </summary>
    /// <param name="content"></param>
    /// <param name="index">Be careful this can result in a indexing loop.</param>
    /// <param name="requestorId">The user ID who is requesting the update.</param>
    /// <param name="owner">Who set the editorial values ('automation'); a person when empty.</param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Content.ContentModel?> UpdateContentAsync(API.Areas.Services.Models.Content.ContentModel content, bool index = false, int? requestorId = null, string? owner = null);

    /// <summary>
    /// Make a request to the API to update the content status for the specified ContentModel.
    /// Will not trigger any re-index or audit trail update
    /// </summary>
    /// <param name="content"></param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Content.ContentModel?> UpdateContentStatusAsync(API.Areas.Services.Models.Content.ContentModel content);

    /// <summary>
    /// Make a request to the API to upload files to S3.
    /// </summary>
    /// <param name="limit">limit</param>
    /// <param name="publishedAfter">publishedAfter</param>
    /// <param name="publishedBefore">publishedBefore</param>
    /// <param name="force">force</param>
    /// <returns>HTTP response message</returns>

    public Task<HttpResponseMessage> UploadFilesToS3Async(
        int? limit = null,
        DateTime? publishedAfter = null,
        DateTime? publishedBefore = null,
        bool force = false);


    /// <summary>
    /// Make a request to the API to upload the file and link to specified content.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="version"></param>
    /// <param name="file"></param>
    /// <param name="fileName"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Content.ContentModel?> UploadFileAsync(long contentId, long version, Stream file, string fileName);

    /// <summary>
    /// Make a request to the API to update the file for the specified ContentModel.
    /// </summary>
    /// <param name="content"></param>
    /// <param name="index">Be careful this can result in a indexing loop.</param>
    /// <param name="requestorId">The user ID who is requesting the update.</param>
    /// <returns></returns>
    public Task<API.Areas.Services.Models.Content.ContentModel?> UpdateFileAsync(API.Areas.Services.Models.Content.ContentModel content, bool index = false, int? requestorId = null);

    /// <summary>
    /// Make a request to the API to find the specified content.
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="source"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Content.ContentModel?> FindContentByUidAsync(string uid, string? source);

    /// <summary>
    /// Make a request to the API to get the specified content.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="includeUserNotifications"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Content.ContentModel?> FindContentByIdAsync(long id, bool includeUserNotifications = false);
    Task<IEnumerable<API.Areas.Services.Models.Content.ContentLinkModel>> FindContentLinksAsync(long contentId, string? value = null);
    Task<API.Areas.Services.Models.Content.ContentLinkModel?> AddContentLinkAsync(long contentId, long linkId, string value);
    Task<API.Areas.Services.Models.Contributor.ContributorModel?> AddContributorAsync(string name);

    /// <summary>
    /// Make a request to the API to get all notification instances for the specified 'contentId'.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Content.NotificationInstanceModel>> GetNotificationsForAsync(long contentId);

    /// <summary>
    /// Make an HTTP request to the api to get the specified image content.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<string?> GetImageFile(long id);
    #endregion

    #region Actions
    /// <summary>
    /// Update the content action.
    /// </summary>
    /// <param name="action"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Content.ContentActionModel?> UpdateContentActionAsync(API.Areas.Services.Models.Content.ContentActionModel action);
    #endregion

    #region Work Orders
    /// <summary>
    /// Make a request to the API and find the work order for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> FindWorkOrderAsync(long id);

    /// <summary>
    /// Make a request to the API and find the work orders for the specified 'contentId'.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.WorkOrder.WorkOrderModel>> FindWorkOrderForContentIdAsync(long contentId);

    /// <summary>
    /// Make a request to the API and add the specified 'workOrder'.
    /// </summary>
    /// <param name="workOrder"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> AddWorkOrderAsync(API.Areas.Services.Models.WorkOrder.WorkOrderModel workOrder);

    /// <summary>
    /// Make a request to the API and update the specified 'workOrder'.
    /// </summary>
    /// <param name="workOrder"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> UpdateWorkOrderAsync(API.Areas.Services.Models.WorkOrder.WorkOrderModel workOrder);
    #endregion

    #region Users
    /// <summary>
    /// Make a request to the API to fetch the user with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.User.UserModel?> GetUserAsync(int id);

    /// <summary>
    /// Make a request to the API to fetch all the users in a distribution list for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.User.UserModel>> GetDistributionListAsync(int id);
    #endregion

    #region Ministers
    /// <summary>
    /// Make a request to the API to fetch the list of all Ministers.
    /// </summary>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Minister.MinisterModel>> GetMinistersAsync();
    #endregion

    #region Notifications
    /// <summary>
    /// Make a request to the API to fetch all the notifications.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Notification.NotificationModel>> FindNotificationsAsync(TNO.Models.Filters.NotificationFilter filter);

    /// <summary>
    /// Make a request to the API to publish the notification and send it to all subscribers.
    /// </summary>
    /// <param name="notificationId"></param>
    /// <returns></returns>
    Task PublishNotificationAsync(int notificationId);

    /// <summary>
    /// Make a request to the API to publish the report and send it to all subscribers.
    /// </summary>
    /// <param name="reportId"></param>
    /// <returns></returns>
    Task PublishReportAsync(int reportId);

    /// <summary>
    /// Make a request to the API to fetch the notification with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Notification.NotificationModel?> GetNotificationAsync(int id);

    /// <summary>
    /// Make a request to the API and add a new notification instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel?> AddNotificationInstanceAsync(API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel instance);

    /// <summary>
    /// Make a request to the API to fetch the content for the specified notification 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    Task<Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>?> FindContentForNotificationIdAsync(int id, int? requestorId);

    /// <summary>
    /// Get the CHES message Ids for the notifications in the specified 'status' and that were sent on or after the 'cutOff' date and time.
    /// </summary>
    /// <param name="status"></param>
    /// <param name="cutOff"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Notification.ChesNotificationMessagesModel>?> GetChesMessagesAsync(Entities.NotificationStatus status, DateTime cutOff);

    /// <summary>
    /// Update the status of the specified notification instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel?> UpdateNotificationInstanceAsync(long instanceId, Entities.NotificationStatus status);
    #endregion

    #region Reports
    /// <summary>
    /// Make a request to the API to fetch the report with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Report.ReportModel?> GetReportAsync(int id);

    /// <summary>
    /// Make a request to the API to fetch the content for the specified report 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="instanceId"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    Task<Dictionary<string, Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>>> FindContentForReportIdAsync(int id, long? instanceId, int? requestorId);

    /// <summary>
    /// Get the current instance for the specified report 'reportId'.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="ownerId"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Report.ReportInstanceModel?> GetCurrentReportInstanceAsync(int reportId, int? ownerId);

    /// <summary>
    /// Get the previous instance for the specified report 'reportId'.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="ownerId"></param>
    /// <param name="qty"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Report.ReportInstanceModel?> GetPreviousReportInstancesAsync(int reportId, int? ownerId = null, int? qty = null);

    /// <summary>
    /// Get the previous instances for the specified report 'reportId'.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="ownerId"></param>
    /// <param name="qty"></param>
    /// <param name="instanceId">Only include instances older than this instance.</param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Report.ReportInstanceModel[]> GetPreviousReportInstancesAsync(int reportId, int? ownerId, int qty, long? instanceId = null);

    /// <summary>
    /// Get historical story input without saved report output or repeated story bodies.
    /// </summary>
    /// <param name="reportId">The report ID.</param>
    /// <param name="ownerId">The instance owner.</param>
    /// <param name="qty">The number of prior sent instances.</param>
    /// <param name="instanceId">Only include older instances.</param>
    /// <returns>Shared stories and section definitions with per-instance references.</returns>
    Task<API.Areas.Services.Models.Report.ReportHistoryModel> GetPreviousReportHistoryAsync(int reportId, int? ownerId, int qty, long? instanceId = null);

    /// <summary>
    /// Get the LLM for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.LLM.LLMModel?> GetLLMAsync(int id);

    /// <summary>
    /// Make a request to the API to fetch the filter for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Admin.Models.Filter.FilterModel?> GetFilterAsync(int id);

    /// <summary>
    /// Make a request to the API to fetch the report instance with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> GetReportInstanceAsync(long id);

    /// <summary>
    /// Make a request to the API to fetch the content for the specified report instance 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceContentModel>> GetContentForReportInstanceIdAsync(long id);

    /// <summary>
    /// Make a request to the API to get the chart data of the report instance. What is missing is computed and stored.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>> GetReportInstanceChartsAsync(long instanceId, int? requestorId);

    /// <summary>
    /// Make a request to the API to compute and store the chart data of the report instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>> GenerateReportInstanceChartsAsync(long instanceId, int? requestorId);

    /// <summary>
    /// Make a request to the API to compute the chart data of a report that will not have an instance.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>> ComputeReportChartsAsync(int reportId, int? requestorId);

    /// <summary>
    /// Make a request to the API and add a new notification instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> AddReportInstanceAsync(API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance);

    /// <summary>
    /// Make a request to the API and update a report instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <param name="updateContent"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> UpdateReportInstanceAsync(API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance, bool updateContent);

    /// <summary>
    /// Make a request to the API to clear all content from folders in this report.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Report.ReportModel?> ClearFoldersInReport(int reportId);

    /// <summary>
    /// Get user report instance for the specified 'id'.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>> GetUserReportInstancesAsync(long instanceId);

    /// <summary>
    /// Add or update user report instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel?> AddOrUpdateUserReportInstanceAsync(API.Areas.Services.Models.ReportInstance.UserReportInstanceModel instance);

    /// <summary>
    /// Add or update user report instances.
    /// </summary>
    /// <param name="instances"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>> AddOrUpdateUserReportInstancesAsync(IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel> instances);

    /// <summary>
    /// Get the CHES message Ids for the reports in the specified 'status' and that were sent on or after the 'cutOff' date and time.
    /// </summary>
    /// <param name="status"></param>
    /// <param name="cutOff"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Report.ChesReportMessagesModel>?> GetChesMessagesAsync(Entities.ReportStatus status, DateTime cutOff);

    /// <summary>
    /// Update the status of the specified report instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> UpdateReportInstanceAsync(long instanceId, Entities.ReportStatus status);

    /// <summary>
    /// Notify the user that the report instance's AI sections are ready.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="userId"></param>
    /// <returns></returns>
    Task NotifyReportAISectionsReadyAsync(long instanceId, int userId);

    /// <summary>
    /// Make a request to the API to issue a link grant for the specified report instance.
    /// A grant lets the link in one send of the report open that instance until the grant expires.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <returns>The token for the link and when it expires, or null when the report instance does not exist.</returns>
    Task<ReportLinkGrantModel?> AddReportLinkGrantAsync(long instanceId);

    /// <summary>
    /// Post the outcome of a test run of an AI section, so the API can hand it to the requestor.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    Task CompleteReportAISectionTestAsync(API.Areas.Services.Models.ReportAIResult.ReportAISectionTestResultModel result);

    /// <summary>
    /// Update the status of the specified report instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="format"></param>
    /// <param name="userId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel?> UpdateUserReportInstanceAsync(long instanceId, Entities.ReportDistributionFormat format, int userId, Entities.ReportStatus status);

    /// <summary>
    /// Update the status of the specified report instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="userId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel?> UpdateAVReportInstanceAsync(long instanceId, int userId, Entities.ReportStatus status);
    #endregion

    #region Event Schedules
    /// <summary>
    /// Make a request to the API to fetch all event schedules.
    /// </summary>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.EventSchedule.EventScheduleModel>> GetEventSchedulesAsync();

    /// <summary>
    /// Make a request to the API for the event schedule for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.EventSchedule.EventScheduleModel?> GetEventScheduleAsync(int id);

    /// <summary>
    /// Make a request to the API to update the event schedule for the specified 'model'.
    /// </summary>
    /// <param name="model"></param>
    /// <param name="retry"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.EventSchedule.EventScheduleModel?> UpdateEventScheduleAsync(API.Areas.Services.Models.EventSchedule.EventScheduleModel model, bool retry = true);
    #endregion

    #region AV Overview
    /// <summary>
    /// Make a request to the API for the evening overview instance for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel?> GetAVOverviewInstanceAsync(long id);

    /// <summary>
    /// Make a request to the API to update the evening overview instance for the specified 'model'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel?> UpdateAVOverviewInstanceAsync(API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel model);


    /// <summary>
    /// Get user report instance for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>> GetUserAVOverviewInstancesAsync(long id);

    /// <summary>
    /// Add or update user report instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel?> AddOrUpdateUserAVOverviewInstanceAsync(API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel instance);

    /// <summary>
    /// Add or update user report instances.
    /// </summary>
    /// <param name="instances"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>> AddOrUpdateUserAVOverviewInstancesAsync(IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel> instances);
    #endregion

    #region Folders
    /// <summary>
    /// Get the folder with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Folder.FolderModel?> GetFolderAsync(int id);

    /// <summary>
    /// Removes the specified content from all folders.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns></returns>
    Task<HttpResponseMessage> RemoveContentFromFoldersAsync(long contentId);

    /// <summary>
    /// Removes the content from the folder based on the folder configuration settings.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<HttpResponseMessage> RemoveContentFromFolder(int id);

    /// <summary>
    /// Purge report history older than the configured retention.
    /// </summary>
    /// <returns></returns>
    Task<API.Areas.Services.Models.History.HistoryPurgeModel?> PurgeReportHistoryAsync();

    /// <summary>
    /// Purge notification history older than the configured retention.
    /// </summary>
    /// <returns></returns>
    Task<API.Areas.Services.Models.History.HistoryPurgeModel?> PurgeNotificationHistoryAsync();

    /// <summary>
    /// Find the stored AI section result for the specified manifest hash.
    /// </summary>
    /// <param name="hash"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?> FindReportAIResultAsync(string hash);

    /// <summary>
    /// Claim the right to generate an AI section result.
    /// </summary>
    /// <param name="claim"></param>
    /// <returns>The claimed result, or null when another generator holds it or it is complete.</returns>
    Task<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?> ClaimReportAIResultAsync(API.Areas.Services.Models.ReportAIResult.ReportAIResultClaimModel claim);

    /// <summary>
    /// Record the outcome of a claimed AI section result.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="completion"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?> CompleteReportAIResultAsync(long id, API.Areas.Services.Models.ReportAIResult.ReportAIResultCompletionModel completion);

    /// <summary>
    /// Find the approved analysis evidence for the specified content, for report synthesis.
    /// </summary>
    /// <param name="contentIds"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Content.ContentEvidenceModel>> FindReportEvidenceAsync(IEnumerable<long> contentIds);

    /// <summary>
    /// Get the Content-Analysis runtime settings (mode and LLM).
    /// </summary>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ContentAnalysis.ContentAnalysisSettingsModel?> GetContentAnalysisSettingsAsync();

    /// <summary>
    /// Get the content's current analysis input.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns>The input, or null when the content does not exist.</returns>
    Task<API.Areas.Services.Models.ContentAnalysis.AnalysisInputModel?> GetAnalysisInputAsync(long contentId);

    /// <summary>
    /// Submit an analysis; the request's run is recorded with it.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.ContentAnalysis.AnalysisSubmitResultModel?> SubmitAnalysisAsync(API.Areas.Services.Models.ContentAnalysis.AnalysisResultModel result);

    /// <summary>
    /// Record the outcome of an analysis request that produced no result (skipped, retrying, or failed).
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="run"></param>
    /// <returns>The content's analysis runs, or null when the content does not exist.</returns>
    Task<TNO.Entities.Models.AnalysisMetadata?> RecordAnalysisRunAsync(long contentId, API.Areas.Services.Models.ContentAnalysis.AnalysisRunRequestModel run);

    /// <summary>
    /// Publish analysis requests to an analysis topic (analysis, backfill, retry, or dead-letter).
    /// </summary>
    /// <param name="topic"></param>
    /// <param name="requests"></param>
    /// <returns>The number of requests published.</returns>
    Task<int> SendAnalysisRequestsAsync(string topic, IEnumerable<TNO.Kafka.Models.AnalysisRequestModel> requests);

    /// <summary>
    /// Get the next page of a Content-Analysis backfill after the specified content ID.
    /// </summary>
    /// <param name="workOrderId"></param>
    /// <param name="afterContentId"></param>
    /// <param name="quantity"></param>
    /// <returns>The page, or null when the backfill does not exist.</returns>
    Task<API.Areas.Services.Models.ContentAnalysis.AnalysisBackfillPageModel?> FindAnalysisBackfillPageAsync(long workOrderId, long afterContentId, int quantity);

    /// <summary>
    /// Rescore the next page of a bulk rescore after the specified content ID.
    /// </summary>
    /// <param name="workOrderId"></param>
    /// <param name="afterContentId"></param>
    /// <param name="quantity"></param>
    /// <returns>The page, or null when the rescore does not exist.</returns>
    Task<API.Areas.Services.Models.TopicScore.TopicRescorePageModel?> RescoreTopicsPageAsync(long workOrderId, long afterContentId, int quantity);

    /// <summary>
    /// Publish a work order request to the Event Handler.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.WorkOrderRequestModel>?> SendMessageAsync(TNO.Kafka.Models.WorkOrderRequestModel request);

    /// <summary>
    /// Get all folders with enabled filters
    /// </summary>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Folder.FolderModel>?> GetFoldersWithFiltersAsync();

    /// <summary>
    /// Add the specified content to the specified folder.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="folderId"></param>
    /// <param name="toBottom"></param>
    /// <returns></returns>
    Task<HttpResponseMessage> AddContentToFolderAsync(long contentId, int folderId, bool toBottom = true);

    /// <summary>
    /// Add the quotes to the specified content.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="quotes"></param>
    /// <returns></returns>
    Task<API.Areas.Services.Models.Content.ContentModel?> AddQuotesToContentAsync(long contentId, IEnumerable<API.Areas.Services.Models.Content.QuoteModel> quotes);
    #endregion

    #region Settings
    /// <summary>
    /// Get all of the settings
    /// </summary>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Services.Models.Setting.SettingModel>?> GetSettingsAsync();
    Task<HttpResponseMessage> GetSettingsResponseAsync();
    Task<HttpResponseMessage> GetSettingsResponseWithEtagAsync(string etag);
    string? GetResponseEtag(HttpResponseMessage response);
    Task<T?> GetResponseDataAsync<T>(HttpResponseMessage response);
    #endregion

    #region Automation
    /// <summary>
    /// Get all configured automation profiles.
    /// </summary>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Admin.Models.Automation.AutomationProfileModel>?> GetAutomationProfilesAsync();

    /// <summary>
    /// Trigger curation for the specified profile.
    /// </summary>
    /// <param name="profileId"></param>
    /// <param name="request"></param>
    /// <returns></returns>
    Task<API.Areas.Admin.Models.Automation.AutomationRunModel?> RunAutomationProfileAsync(int profileId, API.Areas.Admin.Models.Automation.AutomationRunRequestModel? request = null);



    /// <summary>
    /// Prune automation runs older than the specified number of days.
    /// </summary>
    /// <param name="retentionDays"></param>
    /// <returns>The number of runs deleted.</returns>
    Task<int> PruneAutomationRunsAsync(int retentionDays);

    /// <summary>
    /// Get the automation profile for the specified 'profileId'.
    /// </summary>
    /// <param name="profileId"></param>
    /// <returns></returns>
    Task<API.Areas.Admin.Models.Automation.AutomationProfileModel?> GetAutomationProfileAsync(int profileId);

    /// <summary>
    /// Get automation runs, optionally filtered by profile.
    /// </summary>
    /// <param name="profileId"></param>
    /// <returns></returns>
    Task<IEnumerable<API.Areas.Admin.Models.Automation.AutomationRunModel>?> GetAutomationRunsAsync(int? profileId = null);

    /// <summary>
    /// Get the automation run for the specified 'runId'.
    /// </summary>
    /// <param name="runId"></param>
    /// <returns></returns>
    Task<API.Areas.Admin.Models.Automation.AutomationRunModel?> GetAutomationRunAsync(long runId);

    /// <summary>
    /// Update the specified automation run (status, note, completion). The summary is updated
    /// separately via <see cref="UpdateAutomationRunSummaryAsync"/>.
    /// </summary>
    /// <param name="run"></param>
    /// <returns></returns>
    Task<API.Areas.Admin.Models.Automation.AutomationRunModel?> UpdateAutomationRunAsync(API.Areas.Admin.Models.Automation.AutomationRunModel run);

    /// <summary>
    /// Update only the summary of the specified automation run. Sent as the raw request body so a
    /// large summary is never re-escaped as a JSON string property (that path can OOM the service).
    /// </summary>
    /// <param name="runId"></param>
    /// <param name="summary"></param>
    /// <returns></returns>
    Task UpdateAutomationRunSummaryAsync(long runId, string summary);


    /// <summary>
    /// Make a request to the API to atomically claim a queued automation run (Draft -> Running).
    /// </summary>
    /// <param name="runId"></param>
    /// <returns>Whether this caller claimed the run.</returns>
    Task<bool> ClaimAutomationRunAsync(long runId);

    /// <summary>
    /// Append a batch of decision log entries to the specified run (v2 engine).
    /// </summary>
    /// <param name="runId"></param>
    /// <param name="logs"></param>
    /// <returns></returns>
    Task AddAutomationRunLogsAsync(long runId, IEnumerable<API.Areas.Admin.Models.Automation.AutomationRunLogModel> logs);

    /// <summary>
    /// Delete decision log entries created before the specified cutoff (UTC).
    /// </summary>
    /// <param name="cutoffUtc"></param>
    /// <returns>The number of entries deleted.</returns>
    Task<int> PruneAutomationRunLogsAsync(DateTime cutoffUtc);
    #endregion

    #region Live Events
    /// <summary>
    /// Make a request to the API to fetch the live event with the specified 'id'.
    /// </summary>
    Task<API.Models.Live.LiveEventModel?> GetLiveEventAsync(int id);

    /// <summary>
    /// Make a request to the API to fetch the live events that are live.
    /// </summary>
    Task<IEnumerable<API.Models.Live.LiveEventModel>> FindLiveEventsAsync();

    /// <summary>
    /// Make a request to the API to fetch the live event's transcript.
    /// </summary>
    Task<IEnumerable<API.Models.Live.LiveTranscriptModel>> GetLiveTranscriptsAsync(int liveEventId);

    /// <summary>
    /// Make a request to the API to add a final transcript line to the live event.
    /// The API matches it against keyword groups and requests notifications.
    /// </summary>
    Task<API.Models.Live.LiveTranscriptModel?> AddLiveTranscriptAsync(int liveEventId, API.Models.Live.LiveTranscriptModel transcript);

    /// <summary>
    /// Make a request to the API to send the partial text of the line being recognized to browsers.
    /// </summary>
    Task SendLiveInterimAsync(int liveEventId, API.Models.Live.LiveTranscriptModel transcript);

    /// <summary>
    /// Make a request to the API to end the live event.
    /// </summary>
    Task<API.Models.Live.LiveEventModel?> StopLiveEventAsync(int liveEventId, string reason);

    /// <summary>
    /// Make a request to the API to record the content created from the live event's recording.
    /// </summary>
    Task<API.Models.Live.LiveEventModel?> UpdateLiveEventContentAsync(int liveEventId, long contentId);

    /// <summary>
    /// Make a request to the API to fetch the live keyword alert with the specified 'id'.
    /// </summary>
    Task<API.Models.Live.LiveKeywordAlertModel?> GetLiveKeywordAlertAsync(long id);

    /// <summary>
    /// Make a request to the API to determine whether the notification belongs to a live keyword group.
    /// </summary>
    Task<bool> IsLiveKeywordNotificationAsync(int notificationId);
    #endregion
}
