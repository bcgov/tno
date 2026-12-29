using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FTTLib;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.Core.Exceptions;
using TNO.Core.Extensions;
using TNO.Core.Http;
using TNO.Services.Config;

namespace TNO.Services;

/// <summary>
/// ApiService class, provides a way to interact with the API.
/// </summary>
public class ApiService : IApiService
{
    #region Variables
    private readonly JsonSerializerOptions _serializerOptions;
    #endregion

    #region Properties
    /// <summary>
    /// get - Number of sequential failures.
    /// </summary>
    public int FailureCount { get; private set; }

    /// <summary>
    /// get - Service configuration options.
    /// </summary>
    protected ServiceOptions Options { get; private set; }

    /// <summary>
    /// get - HTTP client to make HTTP requests.
    /// </summary>
    public IOpenIdConnectRequestClient OpenClient { get; private set; }

    /// <summary>
    /// get - The logger.
    /// </summary>
    protected ILogger Logger { get; private set; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a ServiceAction object, initializes with specified parameters.
    /// </summary>
    /// <param name="client"></param>
    /// <param name="serializerOptions"></param>
    /// <param name="options"></param>
    /// <param name="logger"></param>
    public ApiService(IOpenIdConnectRequestClient client, IOptions<JsonSerializerOptions> serializerOptions, IOptions<ServiceOptions> options, ILogger<IApiService> logger)
    {
        _serializerOptions = serializerOptions.Value;
        this.OpenClient = client;
        client.Client.Timeout = new TimeSpan(0, 0, 0, 0, options.Value.HttpRequestTimeoutMs);
        this.Options = options.Value;
        this.Logger = logger;
    }
    #endregion

    #region Methods
    #region Helper Methods
    /// <summary>
    /// Depending on configuration the function will either throw the exception if it occurs, or it will return the specified 'defaultResponse'.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="callbackDelegate"></param>
    /// <param name="ignoreError"></param>
    /// <param name="defaultResponse"></param>
    /// <returns></returns>
    public async Task<T> HandleRequestFailure<T>(Func<Task<T>> callbackDelegate, bool ignoreError, T defaultResponse)
    {
        try
        {
            return await callbackDelegate();
        }
        catch (Exception ex)
        {
            // If configured to reuse existing ingests it will ignore the error and continue running.
            if (!ignoreError)
                throw;

            this.Logger.LogError(ex, "Ignoring error and reusing existing ingests");
            return defaultResponse;
        }
    }

    /// <summary>
    /// Self referencing retry method that will log the error and retry the configured number of attempts.
    /// Delays the configured number of milliseconds before retrying.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="request"></param>
    /// <returns></returns>
    protected async Task<T> RetryRequestAsync<T>(Func<Task<T>> callbackDelegate)
    {
        try
        {
            var response = await callbackDelegate();
            this.FailureCount = 0;
            return response;
        }
        catch (HttpClientRequestException ex)
        {
            if (this.Options.RetryLimit <= ++this.FailureCount)
            {
                this.FailureCount = 0;
                throw;
            }

            // Wait before retrying.
            this.Logger.LogError(ex, "Retry attempt {count}. Method:{method} Path:{path} Status:{status}",
                this.FailureCount, ex.Response?.RequestMessage?.Method,
                ex.Response?.RequestMessage?.RequestUri?.AbsolutePath, ex.StatusCode);
            await Task.Delay(this.Options.RetryDelayMS);
            return await RetryRequestAsync<T>(callbackDelegate);
        }
        catch (Exception ex)
        {
            if (this.Options.RetryLimit <= ++this.FailureCount)
            {
                this.FailureCount = 0;
                throw;
            }

            // Wait before retrying.
            this.Logger.LogError(ex, "Retry attempt {count}", this.FailureCount);
            await Task.Delay(this.Options.RetryDelayMS);
            return await RetryRequestAsync<T>(callbackDelegate);
        }
    }

    /// <summary>
    /// Keep trying a request if the failure is caused by an optimistic concurrency error.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="callbackDelegate"></param>
    /// <returns></returns>
    public async Task<T> HandleConcurrencyAsync<T>(Func<Task<T>> callbackDelegate)
    {
        // Keep trying to update the record and handle concurrency errors.
        while (true)
        {
            try
            {
                return await callbackDelegate();
            }
            catch (HttpClientRequestException ex)
            {
                // If it's a concurrency error, keep trying.  Otherwise throw the error.
                var response = ex.Response?.Content.ReadAsStringAsync().Result;
                this.Logger.LogError(ex, "Failed to complete request.  Determining if this is a concurrency error.");
                if (!String.IsNullOrWhiteSpace(response))
                {
                    var json = JsonSerializer.Deserialize<API.Models.ErrorResponseModel>(response, _serializerOptions);
                    if (json != null && json.Type == nameof(Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException))
                    {
                        // A concurrency error can be resolved by loading the latest and reapplying the values.
                        continue;
                    }
                }
                // It wasn't a concurrency error, throw as a real failure.
                throw;
            }
        }
    }

    private static readonly JsonSerializerOptions _errorSerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Determine whether the API rejected the request because the record had changed since it was read.
    /// A request the API answered this way saved nothing.
    /// </summary>
    /// <param name="exception"></param>
    /// <returns></returns>
    public static async Task<bool> IsConcurrencyErrorAsync(Exception exception)
    {
        if (exception is not HttpClientRequestException { Response: not null } requestException) return false;
        try
        {
            var body = await requestException.Response.Content.ReadAsStringAsync();
            if (String.IsNullOrWhiteSpace(body)) return false;
            var error = JsonSerializer.Deserialize<API.Models.ErrorResponseModel>(body, _errorSerializerOptions);
            return error?.Type == nameof(Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException);
        }
        catch (Exception)
        {
            // The body is not the API's error model, a gateway's error page for one.
            return false;
        }
    }
    #endregion

    #region Kafka Methods
    /// <summary>
    /// Publish content to Kafka.
    /// </summary>
    /// <param name="topic"></param>
    /// <param name="content"></param>
    /// <returns></returns>
    public async Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.SourceContent>?> SendMessageAsync(string topic, TNO.Kafka.Models.SourceContent content)
    {
        var url = this.Options.ApiUrl.Append($"kafka/producers/content/{topic}");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.SourceContent>>(url, JsonContent.Create(content)));
    }

    /// <summary>
    /// Publish notification request to Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public async Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.NotificationRequestModel>?> SendMessageAsync(TNO.Kafka.Models.NotificationRequestModel request)
    {
        var url = this.Options.ApiUrl.Append($"kafka/producers/notification");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.NotificationRequestModel>>(url, JsonContent.Create(request)));
    }

    /// <summary>
    /// Publish report request to Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public async Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.ReportRequestModel>?> SendMessageAsync(TNO.Kafka.Models.ReportRequestModel request)
    {
        var url = this.Options.ApiUrl.Append($"kafka/producers/report");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.ReportRequestModel>>(url, JsonContent.Create(request)));
    }

    /// <summary>
    /// Publish event schedule request to Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public async Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.EventScheduleRequestModel>?> SendMessageAsync(TNO.Kafka.Models.EventScheduleRequestModel request)
    {
        var url = this.Options.ApiUrl.Append($"kafka/producers/event");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.EventScheduleRequestModel>>(url, JsonContent.Create(request)));
    }

    /// <summary>
    /// Send indexing message to folder topic in Kafka.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public async Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.IndexRequestModel>?> SendMessageAsync(TNO.Kafka.Models.IndexRequestModel request)
    {
        var url = this.Options.ApiUrl.Append($"kafka/producers/folder");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.IndexRequestModel>>(url, JsonContent.Create(request)));
    }
    #endregion

    #region Lookup Methods
    /// <summary>
    /// Make an HTTP request to the api to get the lookups.
    /// </summary>
    /// <returns></returns>
    public async Task<API.Areas.Editor.Models.Lookup.LookupModel?> GetLookupsAsync()
    {
        var response = await GetLookupsResponseAsync();
        return await GetResponseDataAsync<API.Areas.Editor.Models.Lookup.LookupModel?>(response);
    }
    public async Task<HttpResponseMessage> GetLookupsResponseAsync()
    {
        var url = this.Options.ApiUrl.Append($"editor/lookups");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));
    }
    public async Task<HttpResponseMessage> GetLookupsResponseWithEtagAsync(string etag)
    {
        var url = this.Options.ApiUrl.Append($"editor/lookups");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url, etag));
    }
    #endregion

    #region Tags
    public async Task<HttpResponseMessage> GetTagsResponseWithEtagAsync(string etag)
    {
        var url = this.Options.ApiUrl.Append($"editor/tags");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url, etag));
    }
    #endregion

    #region Data Location Methods
    /// <summary>
    /// Make an HTTP request to the api to get the data location for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<TNO.API.Areas.Services.Models.DataLocation.DataLocationModel?> GetDataLocationAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/data/locations/{id}");
        var response = await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));

        return response.StatusCode switch
        {
            HttpStatusCode.OK => await response.Content.ReadFromJsonAsync<TNO.API.Areas.Services.Models.DataLocation.DataLocationModel>(_serializerOptions),
            HttpStatusCode.NoContent => null,
            _ => throw new HttpClientRequestException(response),
        };
    }

    /// <summary>
    /// Make an HTTP request to the api to get the data location for the specified 'name'.
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public async Task<TNO.API.Areas.Services.Models.DataLocation.DataLocationModel?> GetDataLocationAsync(string name)
    {
        var url = this.Options.ApiUrl.Append($"services/data/locations/{name}");
        var response = await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));

        return response.StatusCode switch
        {
            HttpStatusCode.OK => await response.Content.ReadFromJsonAsync<TNO.API.Areas.Services.Models.DataLocation.DataLocationModel>(_serializerOptions),
            HttpStatusCode.NoContent => null,
            _ => throw new HttpClientRequestException(response),
        };
    }
    #endregion

    #region Connection Methods
    /// <summary>
    /// Make an HTTP request to the api to get the connection.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<TNO.API.Areas.Services.Models.Ingest.ConnectionModel?> GetConnectionAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/connections/{id}");
        var response = await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));

        return response.StatusCode switch
        {
            HttpStatusCode.OK => await response.Content.ReadFromJsonAsync<TNO.API.Areas.Services.Models.Ingest.ConnectionModel>(_serializerOptions),
            HttpStatusCode.NoContent => null,
            _ => throw new HttpClientRequestException(response),
        };
    }
    #endregion

    #region Source Methods
    /// <summary>
    /// Make an HTTP request to the api to fetch all sources.
    /// </summary>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Ingest.SourceModel>?> GetSourcesAsync()
    {
        var response = await GetSourcesResponseAsync();
        return await GetResponseDataAsync<IEnumerable<API.Areas.Services.Models.Ingest.SourceModel>?>(response);
    }

    /// <summary>
    /// Get all sources if etag has changed.
    /// </summary>
    /// <param name="etag"></param>
    /// <returns></returns>
    public async Task<HttpResponseMessage> GetSourcesResponseWithEtagAsync(string etag)
    {
        var url = this.Options.ApiUrl.Append($"services/sources");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url, etag));
    }

    /// <summary>
    /// Get all sources.
    /// </summary>
    /// <returns></returns>
    public async Task<HttpResponseMessage> GetSourcesResponseAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/sources");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));
    }

    /// <summary>
    /// Make an HTTP request to the api to fetch the sources for the specified 'code'.
    /// </summary>
    /// <param name="code"></param>
    /// <returns></returns>
    public async Task<TNO.API.Areas.Services.Models.Ingest.SourceModel?> GetSourceForCodeAsync(string code)
    {
        var url = this.Options.ApiUrl.Append($"services/sources/{code}");
        var response = await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));

        return response.StatusCode switch
        {
            HttpStatusCode.OK => await response.Content.ReadFromJsonAsync<TNO.API.Areas.Services.Models.Ingest.SourceModel>(_serializerOptions),
            HttpStatusCode.NoContent => null,
            _ => throw new HttpClientRequestException(response),
        };
    }
    #endregion

    #region Ingest Methods
    /// <summary>
    /// Make an HTTP request to the api to fetch the ingest for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<TNO.API.Areas.Services.Models.Ingest.IngestModel?> GetIngestAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/ingests/{id}");
        var response = await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));

        return response.StatusCode switch
        {
            HttpStatusCode.OK => await response.Content.ReadFromJsonAsync<TNO.API.Areas.Services.Models.Ingest.IngestModel>(_serializerOptions),
            HttpStatusCode.NoContent => null,
            _ => throw new HttpClientRequestException(response),
        };
    }

    /// <summary>
    /// Make an HTTP request to the api to fetch all ingests.
    /// </summary>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Ingest.IngestModel>?> GetIngestsAsync()
    {
        var response = await GetIngestsResponseAsync();
        return await GetResponseDataAsync<IEnumerable<API.Areas.Services.Models.Ingest.IngestModel>?>(response);
    }
    public async Task<HttpResponseMessage> GetIngestsResponseAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/ingests");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));
    }
    public async Task<HttpResponseMessage> GetIngestsResponseWithEtagAsync(string etag)
    {
        var url = this.Options.ApiUrl.Append($"services/ingests");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url, etag));
    }

    /// <summary>
    /// Make an HTTP request to the api to fetch ingests for the specified ingest type.
    /// </summary>
    /// <param name="ingestType"></param>
    /// <returns></returns>
    public async Task<IEnumerable<TNO.API.Areas.Services.Models.Ingest.IngestModel>> GetIngestsForIngestTypeAsync(string ingestType)
    {
        var url = this.Options.ApiUrl.Append($"services/ingests/for/ingest/type/{ingestType}");
        var result = await RetryRequestAsync(async () => await this.OpenClient.GetAsync<TNO.API.Areas.Services.Models.Ingest.IngestModel[]>(url));
        return result ?? Array.Empty<TNO.API.Areas.Services.Models.Ingest.IngestModel>();
    }

    /// <summary>
    /// Make an HTTP request to the api to fetch the ingest for the specified 'topic'.
    /// </summary>
    /// <param name="topic"></param>
    /// <returns></returns>
    public async Task<IEnumerable<TNO.API.Areas.Services.Models.Ingest.IngestModel>> GetIngestsForTopicAsync(string topic)
    {
        var url = this.Options.ApiUrl.Append($"services/ingests/for/topic/{topic}");
        var result = await RetryRequestAsync(async () => await this.OpenClient.GetAsync<TNO.API.Areas.Services.Models.Ingest.IngestModel[]>(url));
        return result ?? Array.Empty<TNO.API.Areas.Services.Models.Ingest.IngestModel>();
    }

    /// <summary>
    /// Make an HTTP request to the api to update the ingest state.
    /// </summary>
    /// <param name="ingest"></param>
    /// <returns></returns>
    public async Task<TNO.API.Areas.Services.Models.Ingest.IngestModel?> UpdateIngestStateAsync(
        TNO.API.Areas.Services.Models.Ingest.IngestModel ingest)
    {
        var url = this.Options.ApiUrl.Append($"services/ingests/{ingest.Id}/state");
        var jsonString = JsonSerializer.Serialize(ingest);
        return await RetryRequestAsync(async () => await this.OpenClient.SendAsync<TNO.API.Areas.Services.Models.Ingest.IngestModel>(url, HttpMethod.Put, JsonContent.Create(ingest)));
    }
    #endregion

    #region Ingest Schedule Methods
    /// <summary>
    /// Delete specified 'schedule' from ingests.
    /// </summary>
    /// <param name="schedule"></param>
    /// <returns></returns>
    public async Task<TNO.API.Areas.Services.Models.Ingest.ScheduleModel?> DeleteIngestSchedule(TNO.API.Areas.Services.Models.Ingest.IngestScheduleModel schedule)
    {
        var url = this.Options.ApiUrl.Append($"services/ingests/schedules/{schedule.IngestId}");
        return await RetryRequestAsync(async () => await this.OpenClient.DeleteAsync<TNO.API.Areas.Services.Models.Ingest.ScheduleModel>(url, JsonContent.Create(schedule.Schedule)));
    }
    #endregion

    #region Content Reference Methods
    /// <summary>
    /// Make an HTTP request to the api to find the content reference for the specified key.
    /// </summary>
    /// <param name="source"></param>
    /// <param name="uid"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ContentReference.ContentReferenceModel?> FindContentReferenceAsync(string source, string uid)
    {
        var url = this.Options.ApiUrl.Append($"services/content/references/{source}?uid={uid}");
        var response = await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));

        return response.StatusCode switch
        {
            HttpStatusCode.OK => await response.Content.ReadFromJsonAsync<API.Areas.Services.Models.ContentReference.ContentReferenceModel>(_serializerOptions),
            HttpStatusCode.NoContent => null,
            _ => throw new HttpClientRequestException(response),
        };
    }

    /// <summary>
    /// Make an HTTP request to the api to find a page of content references that match the filter.
    /// Supports the sources, status, topic, published and updated date range, page and quantity filters.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.ContentReference.ContentReferenceModel>> FindContentReferencesAsync(TNO.Models.Filters.ContentReferenceFilter filter)
    {
        var query = new List<KeyValuePair<string, string?>>();
        foreach (var source in filter.Sources ?? Array.Empty<string>())
            query.Add(new KeyValuePair<string, string?>("sources", source));
        if (filter.Status.HasValue) query.Add(new KeyValuePair<string, string?>("status", $"{(int)filter.Status.Value}"));
        if (!String.IsNullOrWhiteSpace(filter.Topic)) query.Add(new KeyValuePair<string, string?>("topic", filter.Topic));
        if (filter.PublishedStartOn.HasValue) query.Add(new KeyValuePair<string, string?>("publishedStartOn", filter.PublishedStartOn.Value.ToUniversalTime().ToString("o")));
        if (filter.PublishedEndOn.HasValue) query.Add(new KeyValuePair<string, string?>("publishedEndOn", filter.PublishedEndOn.Value.ToUniversalTime().ToString("o")));
        if (filter.UpdatedStartOn.HasValue) query.Add(new KeyValuePair<string, string?>("updatedStartOn", filter.UpdatedStartOn.Value.ToUniversalTime().ToString("o")));
        if (filter.UpdatedEndOn.HasValue) query.Add(new KeyValuePair<string, string?>("updatedEndOn", filter.UpdatedEndOn.Value.ToUniversalTime().ToString("o")));
        if (filter.Page.HasValue) query.Add(new KeyValuePair<string, string?>("page", $"{filter.Page.Value}"));
        if (filter.Quantity.HasValue) query.Add(new KeyValuePair<string, string?>("quantity", $"{filter.Quantity.Value}"));

        var url = this.Options.ApiUrl.Append(QueryHelpers.AddQueryString("services/content/references", query));
        var result = await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.ContentReference.ContentReferenceModel[]>(url));
        return result ?? Array.Empty<API.Areas.Services.Models.ContentReference.ContentReferenceModel>();
    }

    /// <summary>
    /// Make an HTTP request to the api to add the specified content reference.
    /// </summary>
    /// <param name="contentReference"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ContentReference.ContentReferenceModel?> AddContentReferenceAsync(API.Areas.Services.Models.ContentReference.ContentReferenceModel contentReference)
    {
        var url = this.Options.ApiUrl.Append($"services/content/references");
        var content = JsonContent.Create(contentReference);
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.ContentReference.ContentReferenceModel>(url, content));
    }

    /// <summary>
    /// Make an HTTP request to the api to update the specified content reference.
    /// </summary>
    /// <param name="contentReference"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ContentReference.ContentReferenceModel?> UpdateContentReferenceAsync(
        API.Areas.Services.Models.ContentReference.ContentReferenceModel contentReference)
    {
        var url = this.Options.ApiUrl.Append($"services/content/references/{contentReference.Source}?uid={contentReference.Uid}");
        var content = JsonContent.Create(contentReference);
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.ContentReference.ContentReferenceModel>(url, content));
    }
    #endregion

    #region Content Methods
    /// <summary>
    /// Make an HTTP request to the api to find the specified content.
    /// </summary>
    /// <param name="uid"></param>
    /// <param name="source"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> FindContentByUidAsync(string uid, string? source)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/find?uid={uid}&source={source}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Content.ContentModel?>(url));
    }

    /// <summary>
    /// Make an HTTP request to the api to get the specified content.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="includeUserNotifications"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> FindContentByIdAsync(long id, bool includeUserNotifications = false)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{id}{(includeUserNotifications ? "?includeUserNotifications=true" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Content.ContentModel?>(url));
    }

    /// <summary>
    /// Make an HTTP request to the api to fetch the content links touching the specified content,
    /// optionally filtered by value (e.g. 'duplicate').
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="value"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Content.ContentLinkModel>> FindContentLinksAsync(long contentId, string? value = null)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{contentId}/links{(value != null ? $"?value={System.Web.HttpUtility.UrlEncode(value)}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.Content.ContentLinkModel>>(url))
            ?? Array.Empty<API.Areas.Services.Models.Content.ContentLinkModel>();
    }

    /// <summary>
    /// Make an HTTP request to the api to add a contributor (or return the existing enabled
    /// match by name/alias).
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Contributor.ContributorModel?> AddContributorAsync(string name)
    {
        var url = this.Options.ApiUrl.Append($"services/contributors");
        var model = new API.Areas.Services.Models.Contributor.ContributorModel { Name = name };
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.Contributor.ContributorModel>(url, JsonContent.Create(model)));
    }

    /// <summary>
    /// Make an HTTP request to the api to add a content link (or update its value when the pair
    /// already exists).
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="linkId"></param>
    /// <param name="value"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentLinkModel?> AddContentLinkAsync(long contentId, long linkId, string value)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{contentId}/links");
        var model = new API.Areas.Services.Models.Content.ContentLinkModel { ContentId = contentId, LinkId = linkId, Value = value };
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.Content.ContentLinkModel>(url, JsonContent.Create(model)));
    }

    /// <summary>
    /// Make an HTTP request to the api to get the specified image content.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<string?> GetImageFile(long id)
    {
        var url = Options.ApiUrl.Append($"services/contents/{id}/image");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<string>(url,
            (response) =>
            {
                var isBadRequest = response.StatusCode == HttpStatusCode.BadRequest;
                if (isBadRequest) Logger.LogWarning("Unable to get the image file (id: {id}).", id);
                return isBadRequest;
            }));
    }

    /// <summary>
    /// Make an HTTP request to the api to add the specified content.
    /// </summary>
    /// <param name="content"></param>
    /// <param name="requestorId">The user ID who is requesting the update.</param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> AddContentAsync(
        API.Areas.Services.Models.Content.ContentModel content,
        int? requestorId = null)
    {
        var url = this.Options.ApiUrl.Append($"services/contents{(requestorId.HasValue ? $"?requestorId={requestorId.Value}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.Content.ContentModel>(url, JsonContent.Create(content)));
    }

    /// <summary>
    /// Make an HTTP request to the api to update the content for the specified 'id'.
    /// </summary>
    /// <param name="content"></param>
    /// <param name="index">Be careful this can result in a indexing loop.</param>
    /// <param name="requestorId">The user ID who is requesting the update.</param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> UpdateContentAsync(
        API.Areas.Services.Models.Content.ContentModel content,
        bool index = false,
        int? requestorId = null,
        string? owner = null)
    {
        // 'owner' records who set editorial values (e.g. 'automation'), so Content-Analysis never overwrites them.
        var url = this.Options.ApiUrl.Append($"services/contents/{content.Id}?index={index}{(requestorId.HasValue ? $"&requestorId={requestorId.Value}" : "")}{(String.IsNullOrWhiteSpace(owner) ? "" : $"&owner={Uri.EscapeDataString(owner)}")}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.Content.ContentModel>(url, JsonContent.Create(content)));
    }

    /// <summary>
    /// Make an HTTP request to the api to update the content status for the specified 'id'.
    /// Will not trigger any re-index or audit trail update
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="newStatus"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> UpdateContentStatusAsync(
        API.Areas.Services.Models.Content.ContentModel content)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{content.Id}/status");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.Content.ContentModel>(url, JsonContent.Create(content)));
    }

    /// <summary>
    /// Make an HTTP request to the api to upload the files to S3.
    /// </summary>
    /// <param name="limit"></param>
    /// <param name="publishedAfter"></param>
    /// <param name="publishedBefore"></param>
    /// <param name="force"></param>
    /// <returns></returns>
    public async Task<HttpResponseMessage> UploadFilesToS3Async(
        int? limit = null,
        DateTime? publishedAfter = null,
        DateTime? publishedBefore = null,
        bool force = false)
    {
        var queryParams = new List<string>();
        if (limit.HasValue) queryParams.Add($"limit={limit.Value}");
        if (publishedAfter.HasValue) queryParams.Add($"publishedAfter={publishedAfter.Value:yyyy-MM-dd}");
        if (publishedBefore.HasValue) queryParams.Add($"publishedBefore={publishedBefore.Value:yyyy-MM-dd}");
        if (force) queryParams.Add("force=true");

        var queryString = queryParams.Any() ? $"?{string.Join("&", queryParams)}" : "";
        var url = this.Options.ApiUrl.Append($"editor/storage/upload-files-to-s3{queryString}");

        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync(url, null));
    }
    /// <summary>
    /// Make an HTTP request to the api to upload the file and link to specified content.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="version"></param>
    /// <param name="file"></param>
    /// <param name="fileName"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> UploadFileAsync(long contentId, long version, Stream file, string fileName)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{contentId}/upload?version={version}");
        var fileContent = new StreamContent(file);
        var ext = Path.GetExtension(fileName).Replace(".", "");
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(FTT.GetMimeType(Path.GetFileName(fileName)));
        var form = new MultipartFormDataContent
        {
            { fileContent, "files", fileName }
        };
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.Content.ContentModel>(url, form));
    }

    /// <summary>
    /// Make a request to the API to update the file for the specified ContentModel.
    /// </summary>
    /// <param name="content"></param>
    /// <param name="index">Be careful this can result in a indexing loop.</param>
    /// <param name="requestorId">The user ID who is requesting the update.</param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> UpdateFileAsync(API.Areas.Services.Models.Content.ContentModel content, bool index = false, int? requestorId = null)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{content.Id}/file?index={index}{(requestorId.HasValue ? $"&requestorId={requestorId.Value}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.Content.ContentModel>(url, JsonContent.Create(content)));
    }

    /// <summary>
    /// Make a request to the API to get all notification instances for the specified 'contentId'.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Content.NotificationInstanceModel>> GetNotificationsForAsync(long contentId)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{contentId}/notifications");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.Content.NotificationInstanceModel>>(url)) ??
            Array.Empty<API.Areas.Services.Models.Content.NotificationInstanceModel>();
    }
    #endregion

    #region Actions
    /// <summary>
    /// Update the content action.
    /// </summary>
    /// <param name="action"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentActionModel?> UpdateContentActionAsync(API.Areas.Services.Models.Content.ContentActionModel action)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{action.ContentId}/actions/{action.Id}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.Content.ContentActionModel>(url, JsonContent.Create(action)));
    }
    #endregion

    #region Work Order Methods
    /// <summary>
    /// Make an HTTP request to the api to get the work order for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> FindWorkOrderAsync(long id)
    {
        var url = this.Options.ApiUrl.Append($"services/work/orders/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.WorkOrder.WorkOrderModel>(url));
    }

    /// <summary>
    /// Make a request to the API and find the work orders for the specified 'contentId'.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.WorkOrder.WorkOrderModel>> FindWorkOrderForContentIdAsync(long contentId)
    {
        var url = this.Options.ApiUrl.Append($"services/work/orders/content/{contentId}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.WorkOrder.WorkOrderModel>>(url)) ?? Array.Empty<API.Areas.Services.Models.WorkOrder.WorkOrderModel>();
    }

    /// <summary>
    /// Make a request to the API and add the specified 'workOrder'.
    /// </summary>
    /// <param name="workOrder"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> AddWorkOrderAsync(
        API.Areas.Services.Models.WorkOrder.WorkOrderModel workOrder)
    {
        var url = this.Options.ApiUrl.Append($"services/work/orders");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.WorkOrder.WorkOrderModel>(url, JsonContent.Create(workOrder)));
    }

    /// <summary>
    /// Make an HTTP request to the aip and update the specified 'workOrder'.
    /// </summary>
    /// <param name="workOrder"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.WorkOrder.WorkOrderModel?> UpdateWorkOrderAsync(
        API.Areas.Services.Models.WorkOrder.WorkOrderModel workOrder)
    {
        var url = this.Options.ApiUrl.Append($"services/work/orders/{workOrder.Id}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.WorkOrder.WorkOrderModel>(url, JsonContent.Create(workOrder)));
    }
    #endregion

    #region Notifications
    /// <summary>
    /// Make a request to the API to fetch all the notifications for the specified filter.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Notification.NotificationModel>> FindNotificationsAsync(TNO.Models.Filters.NotificationFilter filter)
    {
        var url = this.Options.ApiUrl.Append($"services/notifications/find");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<IEnumerable<API.Areas.Services.Models.Notification.NotificationModel>>(url, JsonContent.Create(filter))) ?? Array.Empty<API.Areas.Services.Models.Notification.NotificationModel>();
    }

    /// <summary>
    /// Make a request to the API to publish the notification and send it to all subscribers.
    /// </summary>
    /// <param name="notificationId"></param>
    /// <returns></returns>
    public async Task PublishNotificationAsync(int notificationId)
    {
        var url = this.Options.ApiUrl.Append($"services/notifications/{notificationId}/publish");
        await RetryRequestAsync(async () => await this.OpenClient.PostAsync(url));
    }

    /// <summary>
    /// Make a request to the API to publish the report with the specified 'reportId' and send it to
    /// its subscribers (service endpoint; no interactive user required).
    /// </summary>
    /// <param name="reportId"></param>
    /// <returns></returns>
    public async Task PublishReportAsync(int reportId)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/{reportId}/publish");
        await RetryRequestAsync(async () => await this.OpenClient.PostAsync(url));
    }

    /// <summary>
    /// Make a request to the API to fetch the notification with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Notification.NotificationModel?> GetNotificationAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/notifications/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Notification.NotificationModel?>(url));
    }

    /// <summary>
    /// Make a request to the API and add a new notification instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel?> AddNotificationInstanceAsync(API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel instance)
    {
        var url = this.Options.ApiUrl.Append($"services/notification/instances");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel>(url, JsonContent.Create(instance)));
    }

    /// <summary>
    /// Make a request to the API to fetch the content for the specified notification 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    public async Task<Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>?> FindContentForNotificationIdAsync(int id, int? requestorId)
    {
        var url = this.Options.ApiUrl.Append($"services/notifications/{id}/content{(requestorId != null ? $"?requestorId={requestorId}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>>(url));
    }

    /// <summary>
    /// Get the CHES message Ids for the notifications in the specified 'status' and that were sent on or after the 'cutOff' date and time.
    /// </summary>
    /// <param name="status"></param>
    /// <param name="cutOff"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Notification.ChesNotificationMessagesModel>?> GetChesMessagesAsync(Entities.NotificationStatus status, DateTime cutOff)
    {
        var url = this.Options.ApiUrl.Append($"services/notifications/sent/{status}?cutOff={cutOff.ToUniversalTime():o}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.Notification.ChesNotificationMessagesModel>>(url));
    }

    /// <summary>
    /// Update the status of the specified notification instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel?> UpdateNotificationInstanceAsync(long instanceId, Entities.NotificationStatus status)
    {
        var url = this.Options.ApiUrl.Append($"services/notification/instances/{instanceId}/status/{status}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.NotificationInstance.NotificationInstanceModel>(url));
    }
    #endregion

    #region Reports
    /// <summary>
    /// Make a request to the API to fetch the report with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Report.ReportModel?> GetReportAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Report.ReportModel?>(url));
    }

    /// <summary>
    /// Make a request to the API to fetch the content for the specified report 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="instanceId"></param>
    /// <param name="requestorId"></param>
    /// <returns></returns>
    public async Task<Dictionary<string, Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>>> FindContentForReportIdAsync(int id, long? instanceId, int? requestorId)
    {
        var query = new Dictionary<string, string?>();
        if (instanceId.HasValue) query.Add("instanceId", instanceId.Value.ToString());
        if (requestorId.HasValue) query.Add("requestorId", requestorId.Value.ToString());
        var url = this.Options.ApiUrl.Append(QueryHelpers.AddQueryString($"services/reports/{id}/content", query));
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<Dictionary<string, Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>>>(url)) ?? new Dictionary<string, Elastic.Models.SearchResultModel<API.Areas.Services.Models.Content.ContentModel>>();
    }

    /// <summary>
    /// Make a request to the API to clear all content from folders in this report.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Report.ReportModel?> ClearFoldersInReport(int reportId)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/{reportId}/clear/folders");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.Report.ReportModel>(url));
    }

    /// <summary>
    /// Get the current instance for the specified report 'reportId'.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="ownerId"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Report.ReportInstanceModel?> GetCurrentReportInstanceAsync(int reportId, int? ownerId)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/{reportId}/instance{(ownerId.HasValue ? $"?ownerId={ownerId}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Report.ReportInstanceModel?>(url));
    }

    /// <summary>
    /// Get the previous instance for the specified report 'reportId'.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="ownerId"></param>
    /// <param name="qty"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Report.ReportInstanceModel?> GetPreviousReportInstancesAsync(int reportId, int? ownerId = null, int? qty = null)
    {
        var queryParams = new List<string>();
        if (ownerId.HasValue) queryParams.Add($"ownerId={ownerId}");
        if (qty.HasValue) queryParams.Add($"qty={qty}");
        var query = queryParams.Count > 0 ? $"?{string.Join("&", queryParams)}" : "";
        var url = this.Options.ApiUrl.Append($"services/reports/{reportId}/previous-instance{query}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Report.ReportInstanceModel?>(url));
    }

    /// <summary>
    /// Get the previous instances for the specified report 'reportId'.
    /// </summary>
    /// <param name="reportId"></param>
    /// <param name="ownerId"></param>
    /// <param name="qty"></param>
    /// <param name="instanceId">Only include instances older than this instance.</param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Report.ReportInstanceModel[]> GetPreviousReportInstancesAsync(int reportId, int? ownerId, int qty, long? instanceId = null)
    {
        var queryParams = new List<string> { $"qty={qty}" };
        if (ownerId.HasValue) queryParams.Add($"ownerId={ownerId}");
        if (instanceId.HasValue) queryParams.Add($"instanceId={instanceId}");
        var url = this.Options.ApiUrl.Append($"services/reports/{reportId}/previous-instances?{string.Join("&", queryParams)}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Report.ReportInstanceModel[]>(url)) ?? Array.Empty<API.Areas.Services.Models.Report.ReportInstanceModel>();
    }

    /// <summary>
    /// Get historical story input without saved report output or repeated story bodies.
    /// </summary>
    /// <param name="reportId">The report ID.</param>
    /// <param name="ownerId">The instance owner.</param>
    /// <param name="qty">The number of prior sent instances.</param>
    /// <param name="instanceId">Only include older instances.</param>
    /// <returns>Shared stories and section definitions with per-instance references.</returns>
    public async Task<API.Areas.Services.Models.Report.ReportHistoryModel> GetPreviousReportHistoryAsync(int reportId, int? ownerId, int qty, long? instanceId = null)
    {
        var queryParams = new List<string> { $"qty={qty}" };
        if (ownerId.HasValue) queryParams.Add($"ownerId={ownerId}");
        if (instanceId.HasValue) queryParams.Add($"instanceId={instanceId}");
        var url = this.Options.ApiUrl.Append($"services/reports/{reportId}/history?{string.Join("&", queryParams)}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Report.ReportHistoryModel>(url))
            ?? throw new InvalidOperationException("The report history response was empty.");
    }

    /// <summary>
    /// Get the LLM for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.LLM.LLMModel?> GetLLMAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/llms/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.LLM.LLMModel?>(url));
    }

    /// <summary>
    /// Make a request to the API to fetch the filter for the specified 'id'.
    /// Used by the v2 automation engine, whose definitions reference filters by id.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Admin.Models.Filter.FilterModel?> GetFilterAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"admin/filters/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Admin.Models.Filter.FilterModel>(url));
    }

    /// <summary>
    /// Make a request to the API to fetch the report instance with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> GetReportInstanceAsync(long id)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?>(url));
    }

    /// <summary>
    /// Make a request to the API to fetch the content for the specified report instance 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceContentModel>> GetContentForReportInstanceIdAsync(long id)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{id}/content");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceContentModel>>(url))
            ?? Array.Empty<API.Areas.Services.Models.ReportInstance.ReportInstanceContentModel>();
    }

    /// <inheritdoc />
    public async Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>> GetReportInstanceChartsAsync(long instanceId, int? requestorId)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{instanceId}/charts{(requestorId.HasValue ? $"?requestorId={requestorId}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>>(url))
            ?? Array.Empty<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>();
    }

    /// <inheritdoc />
    public async Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>> GenerateReportInstanceChartsAsync(long instanceId, int? requestorId)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{instanceId}/charts{(requestorId.HasValue ? $"?requestorId={requestorId}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>>(url))
            ?? Array.Empty<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>();
    }

    /// <inheritdoc />
    public async Task<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>> ComputeReportChartsAsync(int reportId, int? requestorId)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/{reportId}/charts{(requestorId.HasValue ? $"?requestorId={requestorId}" : "")}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>>(url))
            ?? Array.Empty<API.Areas.Services.Models.ReportInstance.ReportInstanceChartModel>();
    }

    /// <summary>
    /// Make a request to the API and add a new report instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> AddReportInstanceAsync(API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.ReportInstance.ReportInstanceModel>(url, JsonContent.Create(instance)));
    }

    /// <summary>
    /// Make a request to the API and update a report instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <param name="updateContent"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> UpdateReportInstanceAsync(API.Areas.Services.Models.ReportInstance.ReportInstanceModel instance, bool updateContent)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{instance.Id}?updateContent={updateContent}");
        // A failed response can follow a committed write, so this is not retried here: sending the
        // same version again after it was saved fails as a concurrency error. The caller reads the
        // instance again to find out whether it was saved.
        return await this.OpenClient.PutAsync<API.Areas.Services.Models.ReportInstance.ReportInstanceModel>(url, JsonContent.Create(instance));
    }

    /// <summary>
    /// Get user report instance for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>> GetUserReportInstancesAsync(long id)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{id}/responses");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>>(url))
            ?? Array.Empty<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>();
    }

    /// <summary>
    /// Add or update user report instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel?> AddOrUpdateUserReportInstanceAsync(API.Areas.Services.Models.ReportInstance.UserReportInstanceModel instance)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/response");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>(url, JsonContent.Create(instance)));
    }

    /// <summary>
    /// Add or update user report instances.
    /// </summary>
    /// <param name="instances"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>> AddOrUpdateUserReportInstancesAsync(IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel> instances)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/responses");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<IEnumerable<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>>(url, JsonContent.Create(instances))) ?? Array.Empty<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>();
    }

    /// <summary>
    /// Get the CHES message Ids for the reports in the specified 'status' and that were sent on or after the 'cutOff' date and time.
    /// </summary>
    /// <param name="status"></param>
    /// <param name="cutOff"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Report.ChesReportMessagesModel>?> GetChesMessagesAsync(Entities.ReportStatus status, DateTime cutOff)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/sent/{status}?cutOff={cutOff.ToUniversalTime():o}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.Report.ChesReportMessagesModel>>(url));
    }

    /// <summary>
    /// Update the status of the specified report instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportInstance.ReportInstanceModel?> UpdateReportInstanceAsync(long instanceId, Entities.ReportStatus status)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{instanceId}/status/{status}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.ReportInstance.ReportInstanceModel>(url));
    }

    /// <summary>
    /// Notify the user that the report instance's AI sections are ready.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="userId"></param>
    /// <returns></returns>
    public async Task NotifyReportAISectionsReadyAsync(long instanceId, int userId)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{instanceId}/ai-sections/ready/{userId}");
        await RetryRequestAsync(async () => await this.OpenClient.PostAsync(url));
    }

    /// <summary>
    /// Make a request to the API to issue a link grant for the specified report instance.
    /// A grant lets the link in one send of the report open that instance until the grant expires.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <returns>The token for the link and when it expires, or null when the report instance does not exist.</returns>
    public async Task<ReportLinkGrantModel?> AddReportLinkGrantAsync(long instanceId)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{instanceId}/link-grants");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<ReportLinkGrantModel>(url));
    }

    /// <summary>
    /// Post the outcome of a test run of an AI section, so the API can hand it to the requestor.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    public async Task CompleteReportAISectionTestAsync(API.Areas.Services.Models.ReportAIResult.ReportAISectionTestResultModel result)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/ai-tests/{result.TestId}");
        await RetryRequestAsync(async () => await this.OpenClient.PostAsync(url, JsonContent.Create(result)));
    }

    /// <summary>
    /// Update the status of the specified report instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="format"></param>
    /// <param name="userId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel?> UpdateUserReportInstanceAsync(long instanceId, Entities.ReportDistributionFormat format, int userId, Entities.ReportStatus status)
    {
        var url = this.Options.ApiUrl.Append($"services/report/instances/{instanceId}/{format}/{userId}/status/{status}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.ReportInstance.UserReportInstanceModel>(url));
    }

    /// <summary>
    /// Update the status of the specified report instance.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="userId"></param>
    /// <param name="status"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel?> UpdateAVReportInstanceAsync(long instanceId, int userId, Entities.ReportStatus status)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/av/overviews/{instanceId}/{userId}/status/{status}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>(url));
    }
    #endregion

    #region Users
    /// <summary>
    /// Make a request to the API to fetch the user with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.User.UserModel?> GetUserAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/users/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.User.UserModel?>(url));
    }


    /// <summary>
    /// Make a request to the API to fetch all the users in a distribution list for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.User.UserModel>> GetDistributionListAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/users/{id}/distribution");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.User.UserModel>>(url)) ?? Array.Empty<API.Areas.Services.Models.User.UserModel>();
    }
    #endregion

    #region Ministers
    /// <summary>
    /// Make a request to the API to fetch the list of all Ministers.
    /// </summary>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Minister.MinisterModel>> GetMinistersAsync()
    {
        var url = this.Options.ApiUrl.Append($"editor/ministers");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.Minister.MinisterModel>>(url)) ?? Array.Empty<API.Areas.Services.Models.Minister.MinisterModel>();
    }

    #endregion

    #region Event Schedules
    /// <summary>
    /// Make a request to the API to fetch all event schedules.
    /// </summary>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.EventSchedule.EventScheduleModel>> GetEventSchedulesAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/events/schedules");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.EventSchedule.EventScheduleModel>>(url)) ?? Array.Empty<API.Areas.Services.Models.EventSchedule.EventScheduleModel>();
    }

    /// <summary>
    /// Make a request to the API for the event schedule for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.EventSchedule.EventScheduleModel?> GetEventScheduleAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/events/schedules/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.EventSchedule.EventScheduleModel?>(url));
    }

    /// <summary>
    /// Make a request to the API to update the event schedule for the specified 'model'.
    /// The most common issue with this endpoint is concurrency errors.  Retrying won't fix that, so use the HandleConcurrency function and set retry = false.
    /// </summary>
    /// <param name="model"></param>
    /// <param name="retry"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.EventSchedule.EventScheduleModel?> UpdateEventScheduleAsync(API.Areas.Services.Models.EventSchedule.EventScheduleModel model, bool retry = true)
    {
        var url = this.Options.ApiUrl.Append($"services/events/schedules/{model.Id}");

        if (retry)
            return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.EventSchedule.EventScheduleModel?>(url, JsonContent.Create(model)));
        else
            return await this.OpenClient.PutAsync<API.Areas.Services.Models.EventSchedule.EventScheduleModel?>(url, JsonContent.Create(model));
    }
    #endregion

    #region AV Overview
    /// <summary>
    /// Make a request to the API for the evening overview instance for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel?> GetAVOverviewInstanceAsync(long id)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/av/overviews/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel?>(url));
    }

    /// <summary>
    /// Make a request to the API to update the evening overview instance for the specified 'model'.
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel?> UpdateAVOverviewInstanceAsync(API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel model)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/av/overviews/{model.Id}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.AVOverview.AVOverviewInstanceModel?>(url, JsonContent.Create(model)));
    }

    /// <summary>
    /// Get user report instance for the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>> GetUserAVOverviewInstancesAsync(long id)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/av/overviews/{id}/responses");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>>(url))
            ?? Array.Empty<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>();
    }

    /// <summary>
    /// Add or update user report instance.
    /// </summary>
    /// <param name="instance"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel?> AddOrUpdateUserAVOverviewInstanceAsync(API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel instance)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/av/overviews/response");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>(url, JsonContent.Create(instance)));
    }

    /// <summary>
    /// Add or update user report instances.
    /// </summary>
    /// <param name="instances"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>> AddOrUpdateUserAVOverviewInstancesAsync(IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel> instances)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/av/overviews/responses");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<IEnumerable<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>>(url, JsonContent.Create(instances))) ?? Array.Empty<API.Areas.Services.Models.AVOverview.UserAVOverviewInstanceModel>();
    }
    #endregion

    #region Folders
    /// <summary>
    /// Get the folder with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Folder.FolderModel?> GetFolderAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/folders/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.Folder.FolderModel?>(url));
    }

    /// <summary>
    /// Removes the specified content from all folders.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns></returns>
    public async Task<HttpResponseMessage> RemoveContentFromFoldersAsync(long contentId)
    {
        var url = this.Options.ApiUrl.Append($"services/folders/content/{contentId}");
        return await RetryRequestAsync(async () => await this.OpenClient.DeleteAsync(url));
    }

    /// <summary>
    /// Removes the content from the folder based on the folder configuration settings.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<HttpResponseMessage> RemoveContentFromFolder(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/folders/{id}/clean");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync(url));
    }

    /// <summary>
    /// Purge report history older than the configured retention.
    /// </summary>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.History.HistoryPurgeModel?> PurgeReportHistoryAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/history/reports/purge");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.History.HistoryPurgeModel?>(url));
    }

    /// <summary>
    /// Purge notification history older than the configured retention.
    /// </summary>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.History.HistoryPurgeModel?> PurgeNotificationHistoryAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/history/notifications/purge");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.History.HistoryPurgeModel?>(url));
    }

    /// <summary>
    /// Find the stored AI section result for the specified manifest hash.
    /// </summary>
    /// <param name="hash"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?> FindReportAIResultAsync(string hash)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/ai-results/{hash}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?>(url));
    }

    /// <summary>
    /// Claim the right to generate an AI section result.
    /// </summary>
    /// <param name="claim"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?> ClaimReportAIResultAsync(API.Areas.Services.Models.ReportAIResult.ReportAIResultClaimModel claim)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/ai-results/claim");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?>(url, JsonContent.Create(claim)));
    }

    /// <summary>
    /// Record the outcome of a claimed AI section result.
    /// </summary>
    /// <param name="id"></param>
    /// <param name="completion"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?> CompleteReportAIResultAsync(long id, API.Areas.Services.Models.ReportAIResult.ReportAIResultCompletionModel completion)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/ai-results/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Services.Models.ReportAIResult.ReportAIResultModel?>(url, JsonContent.Create(completion)));
    }

    /// <summary>
    /// Find the approved analysis evidence for the specified content, for report synthesis.
    /// </summary>
    /// <param name="contentIds"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Content.ContentEvidenceModel>> FindReportEvidenceAsync(IEnumerable<long> contentIds)
    {
        var url = this.Options.ApiUrl.Append($"services/reports/ai-results/evidence");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<IEnumerable<API.Areas.Services.Models.Content.ContentEvidenceModel>>(url, JsonContent.Create(contentIds.ToArray())))
            ?? Array.Empty<API.Areas.Services.Models.Content.ContentEvidenceModel>();
    }

    /// <summary>
    /// Get the Content-Analysis runtime settings (mode and LLM).
    /// </summary>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ContentAnalysis.ContentAnalysisSettingsModel?> GetContentAnalysisSettingsAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/analysis/settings");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.ContentAnalysis.ContentAnalysisSettingsModel?>(url));
    }

    /// <summary>
    /// Get the content's current analysis input.
    /// </summary>
    /// <param name="contentId"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ContentAnalysis.AnalysisInputModel?> GetAnalysisInputAsync(long contentId)
    {
        var url = this.Options.ApiUrl.Append($"services/analysis/contents/{contentId}/input");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.ContentAnalysis.AnalysisInputModel?>(url));
    }

    /// <summary>
    /// Submit an analysis; the request's run is recorded with it.
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ContentAnalysis.AnalysisSubmitResultModel?> SubmitAnalysisAsync(API.Areas.Services.Models.ContentAnalysis.AnalysisResultModel result)
    {
        var url = this.Options.ApiUrl.Append($"services/analysis/contents/{result.ContentId}/result");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.ContentAnalysis.AnalysisSubmitResultModel?>(url, JsonContent.Create(result)));
    }

    /// <summary>
    /// Record the outcome of an analysis request that produced no result (skipped, retrying, or failed).
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="run"></param>
    /// <returns></returns>
    public async Task<TNO.Entities.Models.AnalysisMetadata?> RecordAnalysisRunAsync(long contentId, API.Areas.Services.Models.ContentAnalysis.AnalysisRunRequestModel run)
    {
        var url = this.Options.ApiUrl.Append($"services/analysis/contents/{contentId}/runs");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<TNO.Entities.Models.AnalysisMetadata?>(url, JsonContent.Create(run)));
    }

    /// <summary>
    /// Publish analysis requests to an analysis topic (analysis, backfill, retry, or dead-letter).
    /// </summary>
    /// <param name="topic"></param>
    /// <param name="requests"></param>
    /// <returns></returns>
    public async Task<int> SendAnalysisRequestsAsync(string topic, IEnumerable<TNO.Kafka.Models.AnalysisRequestModel> requests)
    {
        var url = this.Options.ApiUrl.Append($"kafka/producers/analysis/{topic}");
        var models = requests.ToArray();
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<int>(url, JsonContent.Create(models)));
    }

    /// <summary>
    /// Get the next page of a Content-Analysis backfill after the specified content ID.
    /// </summary>
    /// <param name="workOrderId"></param>
    /// <param name="afterContentId"></param>
    /// <param name="quantity"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.ContentAnalysis.AnalysisBackfillPageModel?> FindAnalysisBackfillPageAsync(long workOrderId, long afterContentId, int quantity)
    {
        var url = this.Options.ApiUrl.Append($"services/analysis/backfills/{workOrderId}/page?after={afterContentId}&quantity={quantity}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Services.Models.ContentAnalysis.AnalysisBackfillPageModel?>(url));
    }

    /// <summary>
    /// Rescore the next page of a bulk rescore after the specified content ID.
    /// </summary>
    /// <param name="workOrderId"></param>
    /// <param name="afterContentId"></param>
    /// <param name="quantity"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.TopicScore.TopicRescorePageModel?> RescoreTopicsPageAsync(long workOrderId, long afterContentId, int quantity)
    {
        var url = this.Options.ApiUrl.Append($"services/topic-scores/rescores/{workOrderId}/pages?after={afterContentId}&quantity={quantity}");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.TopicScore.TopicRescorePageModel?>(url));
    }

    /// <summary>
    /// Publish a work order request to the Event Handler.
    /// </summary>
    /// <param name="request"></param>
    /// <returns></returns>
    public async Task<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.WorkOrderRequestModel>?> SendMessageAsync(TNO.Kafka.Models.WorkOrderRequestModel request)
    {
        var url = this.Options.ApiUrl.Append($"kafka/producers/work-order");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Kafka.Models.DeliveryResultModel<TNO.Kafka.Models.WorkOrderRequestModel>>(url, JsonContent.Create(request)));
    }

    /// <summary>
    /// Get all folders with enabled filters
    /// </summary>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Services.Models.Folder.FolderModel>?> GetFoldersWithFiltersAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/folders/with-filters");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Services.Models.Folder.FolderModel>?>(url));
    }

    /// <summary>
    /// Add the specified content to the specified folder.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="folderId"></param>
    /// <param name="toBottom"></param>
    /// <returns></returns>
    public async Task<HttpResponseMessage> AddContentToFolderAsync(long contentId, int folderId, bool toBottom = true)
    {
        var url = this.Options.ApiUrl.Append($"services/folders/{folderId}/contents/{contentId}?bottom={toBottom}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync(url));
    }
    #endregion

    #region Quotes
    /// <summary>
    /// Add the quotes to the specified content.
    /// </summary>
    /// <param name="contentId"></param>
    /// <param name="quotes"></param>
    /// <returns></returns>
    public async Task<API.Areas.Services.Models.Content.ContentModel?> AddQuotesToContentAsync(long contentId, IEnumerable<API.Areas.Services.Models.Content.QuoteModel> quotes)
    {
        var url = this.Options.ApiUrl.Append($"services/contents/{contentId}/quotes");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Services.Models.Content.ContentModel?>(url, JsonContent.Create(quotes)));
    }
    #endregion

    #region Settings
    /// <summary>
    /// Get all of the settings
    /// </summary>
    /// <returns></returns>
    public async Task<T?> GetResponseDataAsync<T>(HttpResponseMessage response)
    {
        return await this.OpenClient.DeserializeAsync<T>(response);
    }
    public string? GetResponseEtag(HttpResponseMessage response)
    {
        return response.Headers.FirstOrDefault(x => x.Key == "ETag").Value?.ToList().FirstOrDefault();
    }
    public async Task<IEnumerable<API.Areas.Services.Models.Setting.SettingModel>?> GetSettingsAsync()
    {
        var response = await GetSettingsResponseAsync();
        return await GetResponseDataAsync<IEnumerable<API.Areas.Services.Models.Setting.SettingModel>?>(response);
    }

    public async Task<HttpResponseMessage> GetSettingsResponseAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/settings");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url));
    }

    public async Task<HttpResponseMessage> GetSettingsResponseWithEtagAsync(string etag)
    {
        var url = this.Options.ApiUrl.Append($"services/settings");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync(url, etag));
    }

    #endregion

    #region Automation
    /// <summary>
    /// Get all configured automation profiles.
    /// </summary>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Admin.Models.Automation.AutomationProfileModel>?> GetAutomationProfilesAsync()
    {
        var url = this.Options.ApiUrl.Append("admin/automation/profiles");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Admin.Models.Automation.AutomationProfileModel>>(url));
    }

    /// <summary>
    /// Trigger an automation run for the specified profile.
    /// </summary>
    /// <param name="profileId"></param>
    /// <param name="request"></param>
    /// <returns></returns>
    public async Task<API.Areas.Admin.Models.Automation.AutomationRunModel?> RunAutomationProfileAsync(int profileId, API.Areas.Admin.Models.Automation.AutomationRunRequestModel? request = null)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/profiles/{profileId}/run");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Areas.Admin.Models.Automation.AutomationRunModel>(url, JsonContent.Create(request ?? new API.Areas.Admin.Models.Automation.AutomationRunRequestModel())));
    }



    /// <summary>
    /// Prune automation runs older than the specified number of days.
    /// </summary>
    /// <param name="retentionDays"></param>
    /// <returns>The number of runs deleted.</returns>
    public async Task<int> PruneAutomationRunsAsync(int retentionDays)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/runs/prune?days={retentionDays}");
        return await RetryRequestAsync(async () => await this.OpenClient.DeleteAsync<int>(url));
    }

    /// <summary>
    /// Get the automation profile for the specified 'profileId'.
    /// </summary>
    /// <param name="profileId"></param>
    /// <returns></returns>
    public async Task<API.Areas.Admin.Models.Automation.AutomationProfileModel?> GetAutomationProfileAsync(int profileId)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/profiles/{profileId}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Admin.Models.Automation.AutomationProfileModel>(url));
    }

    /// <summary>
    /// Get automation runs, optionally filtered by profile.
    /// </summary>
    /// <param name="profileId"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Areas.Admin.Models.Automation.AutomationRunModel>?> GetAutomationRunsAsync(int? profileId = null)
    {
        var query = profileId.HasValue ? $"?profileId={profileId}" : "";
        var url = this.Options.ApiUrl.Append($"admin/automation/runs{query}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<IEnumerable<API.Areas.Admin.Models.Automation.AutomationRunModel>>(url));
    }

    /// <summary>
    /// Get the automation run for the specified 'runId'.
    /// </summary>
    /// <param name="runId"></param>
    /// <returns></returns>
    public async Task<API.Areas.Admin.Models.Automation.AutomationRunModel?> GetAutomationRunAsync(long runId)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/runs/{runId}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Areas.Admin.Models.Automation.AutomationRunModel>(url));
    }

    /// <summary>
    /// Update the specified automation run (status, note, completion, summary).
    /// </summary>
    /// <param name="run"></param>
    /// <returns></returns>
    public async Task<API.Areas.Admin.Models.Automation.AutomationRunModel?> UpdateAutomationRunAsync(API.Areas.Admin.Models.Automation.AutomationRunModel run)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/runs/{run.Id}");
        // The summary is persisted separately (see UpdateAutomationRunSummaryAsync); it can be very
        // large and must never be re-escaped as a JSON string property on this model - that path
        // allocates a huge single buffer and throws OutOfMemoryException on big runs.
        var summary = run.Summary;
        run.Summary = null;
        try
        {
            return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Areas.Admin.Models.Automation.AutomationRunModel>(url, JsonContent.Create(run)));
        }
        finally
        {
            run.Summary = summary;
        }
    }

    /// <summary>
    /// Update only the summary of the specified automation run. The summary (already-serialized
    /// JSON) is sent as the raw request body rather than wrapped in the run model, so it is never
    /// escaped/re-escaped into one large buffer - the allocation that OOMs on large runs.
    /// </summary>
    /// <param name="runId"></param>
    /// <param name="summary"></param>
    /// <returns></returns>
    public async Task UpdateAutomationRunSummaryAsync(long runId, string summary)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/runs/{runId}/summary");
        await RetryRequestAsync<HttpResponseMessage>(async () =>
        {
            var response = await this.OpenClient.PutAsync(url, new StringContent(summary, System.Text.Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
            return response;
        });
    }

    /// <summary>
    /// Make a request to the API to atomically claim a queued automation run (Draft -> Running).
    /// </summary>
    /// <param name="runId"></param>
    /// <returns>Whether this caller claimed the run.</returns>
    public async Task<bool> ClaimAutomationRunAsync(long runId)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/runs/{runId}/claim");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<bool>(url));
    }

    /// <summary>
    /// Append a batch of decision log entries to the specified run (v2 engine). Sent in chunks so
    /// a step with many entries never builds one huge request body.
    /// </summary>
    /// <param name="runId"></param>
    /// <param name="logs"></param>
    /// <returns></returns>
    public async Task AddAutomationRunLogsAsync(long runId, IEnumerable<API.Areas.Admin.Models.Automation.AutomationRunLogModel> logs)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/runs/{runId}/logs");
        foreach (var chunk in logs.Chunk(20))
        {
            await RetryRequestAsync<HttpResponseMessage>(async () =>
            {
                var response = await this.OpenClient.PostAsync(url, JsonContent.Create(chunk));
                response.EnsureSuccessStatusCode();
                return response;
            });
        }
    }

    /// <summary>
    /// Delete decision log entries created before the specified cutoff (UTC). The log retention
    /// (current date) is independent of the run-history retention.
    /// </summary>
    /// <param name="cutoffUtc"></param>
    /// <returns>The number of entries deleted.</returns>
    public async Task<int> PruneAutomationRunLogsAsync(DateTime cutoffUtc)
    {
        var url = this.Options.ApiUrl.Append($"admin/automation/runs/logs/prune?cutoff={Uri.EscapeDataString(cutoffUtc.ToString("O"))}");
        return await RetryRequestAsync(async () => await this.OpenClient.DeleteAsync<int>(url));
    }
    #endregion


    #region Live Events
    /// <summary>
    /// Make a request to the API to fetch the live event with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Models.Live.LiveEventModel?> GetLiveEventAsync(int id)
    {
        var url = this.Options.ApiUrl.Append($"services/live-events/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Models.Live.LiveEventModel?>(url));
    }

    /// <summary>
    /// Make a request to the API to fetch the live events that are live.
    /// </summary>
    /// <returns></returns>
    public async Task<IEnumerable<API.Models.Live.LiveEventModel>> FindLiveEventsAsync()
    {
        var url = this.Options.ApiUrl.Append($"services/live-events?status={TNO.Entities.LiveEventStatus.Live}");
        var result = await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Models.Live.LiveEventModel[]>(url));
        return result ?? Array.Empty<API.Models.Live.LiveEventModel>();
    }

    /// <summary>
    /// Make a request to the API to fetch the live event's transcript.
    /// </summary>
    /// <param name="liveEventId"></param>
    /// <returns></returns>
    public async Task<IEnumerable<API.Models.Live.LiveTranscriptModel>> GetLiveTranscriptsAsync(int liveEventId)
    {
        var url = this.Options.ApiUrl.Append($"services/live-events/{liveEventId}/transcripts");
        var result = await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Models.Live.LiveTranscriptModel[]>(url));
        return result ?? Array.Empty<API.Models.Live.LiveTranscriptModel>();
    }

    /// <summary>
    /// Make a request to the API to add a final transcript line to the live event.
    /// </summary>
    /// <param name="liveEventId"></param>
    /// <param name="transcript"></param>
    /// <returns></returns>
    public async Task<API.Models.Live.LiveTranscriptModel?> AddLiveTranscriptAsync(int liveEventId, API.Models.Live.LiveTranscriptModel transcript)
    {
        var url = this.Options.ApiUrl.Append($"services/live-events/{liveEventId}/transcripts");
        return await RetryRequestAsync(async () => await this.OpenClient.PostAsync<API.Models.Live.LiveTranscriptModel>(url, JsonContent.Create(transcript)));
    }

    /// <summary>
    /// Make a request to the API to send the partial text of the line being recognized to browsers.
    /// </summary>
    /// <param name="liveEventId"></param>
    /// <param name="transcript"></param>
    /// <returns></returns>
    public async Task SendLiveInterimAsync(int liveEventId, API.Models.Live.LiveTranscriptModel transcript)
    {
        var url = this.Options.ApiUrl.Append($"services/live-events/{liveEventId}/interim");
        var response = await this.OpenClient.PostAsync(url, JsonContent.Create(transcript));
        response.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Make a request to the API to end the live event.
    /// </summary>
    /// <param name="liveEventId"></param>
    /// <param name="reason"></param>
    /// <returns></returns>
    public async Task<API.Models.Live.LiveEventModel?> StopLiveEventAsync(int liveEventId, string reason)
    {
        var url = this.Options.ApiUrl.Append($"services/live-events/{liveEventId}/stop?reason={Uri.EscapeDataString(reason)}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Models.Live.LiveEventModel>(url));
    }

    /// <summary>
    /// Make a request to the API to record the content created from the live event's recording.
    /// </summary>
    /// <param name="liveEventId"></param>
    /// <param name="contentId"></param>
    /// <returns></returns>
    public async Task<API.Models.Live.LiveEventModel?> UpdateLiveEventContentAsync(int liveEventId, long contentId)
    {
        var url = this.Options.ApiUrl.Append($"services/live-events/{liveEventId}/content/{contentId}");
        return await RetryRequestAsync(async () => await this.OpenClient.PutAsync<API.Models.Live.LiveEventModel>(url));
    }

    /// <summary>
    /// Make a request to the API to fetch the live keyword alert with the specified 'id'.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<API.Models.Live.LiveKeywordAlertModel?> GetLiveKeywordAlertAsync(long id)
    {
        var url = this.Options.ApiUrl.Append($"services/live-keyword-alerts/{id}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<API.Models.Live.LiveKeywordAlertModel?>(url));
    }

    /// <summary>
    /// Make a request to the API to determine whether the notification belongs to a live keyword group.
    /// </summary>
    /// <param name="notificationId"></param>
    /// <returns></returns>
    public async Task<bool> IsLiveKeywordNotificationAsync(int notificationId)
    {
        var url = this.Options.ApiUrl.Append($"services/live-keyword-alerts/notifications/{notificationId}");
        return await RetryRequestAsync(async () => await this.OpenClient.GetAsync<bool>(url));
    }
    #endregion
    #endregion
}
