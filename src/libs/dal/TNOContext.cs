using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.Core.Extensions;
using TNO.DAL.Config;
using TNO.DAL.Configuration;
using TNO.DAL.Extensions;
using TNO.Entities;

namespace TNO.DAL;

public partial class TNOContext : DbContext
{
    #region Variables
    private readonly ILogger? _logger;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly JsonSerializerOptions? _serializerOptions;
    private readonly TopicScoreOptions _topicScoreOptions = new();
    #endregion

    #region Properties
    #region Admin
    public DbSet<SystemMessage> SystemMessages => Set<SystemMessage>();
    public DbSet<Cache> Cache => Set<Cache>();
    public DbSet<TopicScoreRule> TopicScoreRules => Set<TopicScoreRule>();
    public DbSet<SourceMetric> SourceMetrics => Set<SourceMetric>();
    public DbSet<Metric> Metrics => Set<Metric>();
    public DbSet<Sentiment> Sentiments => Set<Sentiment>();
    public DbSet<EarnedMedia> EarnedMedias => Set<EarnedMedia>();
    public DbSet<Minister> Ministers => Set<Minister>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<Setting> Settings => Set<Setting>();
    #endregion

    #region Ingest
    public DbSet<IngestType> IngestTypes => Set<IngestType>();
    public DbSet<Ingest> Ingests => Set<Ingest>();
    public DbSet<IngestState> IngestStates => Set<IngestState>();
    public DbSet<IngestSchedule> IngestSchedules => Set<IngestSchedule>();
    public DbSet<Connection> Connections => Set<Connection>();
    public DbSet<DataLocation> DataLocations => Set<DataLocation>();
    public DbSet<IngestDataLocation> IngestDataLocations => Set<IngestDataLocation>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    #endregion

    #region Content
    public DbSet<OrphanScan> OrphanScans => Set<OrphanScan>();
    public DbSet<OrphanScanResult> OrphanScanResults => Set<OrphanScanResult>();
    public DbSet<Content> Contents => Set<Content>();
    public DbSet<ContentLog> ContentLogs => Set<ContentLog>();
    public DbSet<ContentReference> ContentReferences => Set<ContentReference>();
    public DbSet<ContentLink> ContentLinks => Set<ContentLink>();
    public DbSet<FileReference> FileReferences => Set<FileReference>();
    public DbSet<ContentTag> ContentTags => Set<ContentTag>();
    public DbSet<ContentTopic> ContentTopics => Set<ContentTopic>();
    public DbSet<ContentLabel> ContentLabels => Set<ContentLabel>();
    public DbSet<ContentTonePool> ContentTonePools => Set<ContentTonePool>();
    public DbSet<ContentAction> ContentActions => Set<ContentAction>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<ContentAnalysis> ContentAnalyses => Set<ContentAnalysis>();
    public DbSet<AnalysisTopic> AnalysisTopics => Set<AnalysisTopic>();
    public DbSet<ContentFieldOwnership> ContentFieldOwnerships => Set<ContentFieldOwnership>();
    #endregion

    #region Content Metadata
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<License> Licenses => Set<License>();
    public DbSet<Series> Series => Set<Series>();
    public DbSet<Contributor> Contributors => Set<Contributor>();
    public DbSet<ContentTypeAction> ContentTypeActions => Set<ContentTypeAction>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<MediaType> MediaTypes => Set<MediaType>();
    public DbSet<Entities.Action> Actions => Set<Entities.Action>();
    public DbSet<TonePool> TonePools => Set<TonePool>();
    public DbSet<Topic> Topics => Set<Topic>();
    #endregion

    #region Accounts
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<User> Users => Set<User>();
    public DbSet<UserOrganization> UserOrganizations => Set<UserOrganization>();
    public DbSet<TimeTracking> TimeTrackings => Set<TimeTracking>();
    public DbSet<UserSource> UserSources => Set<UserSource>();
    public DbSet<UserMediaType> UserMediaTypes => Set<UserMediaType>();

    public DbSet<UserColleague> UserColleagues => Set<UserColleague>();

    public DbSet<UserDistribution> UserDistributions => Set<UserDistribution>();
    #endregion

    #region ReportResults
    public IQueryable<CBRAReportStaffSummary> GetCbraReportStaffSummary(DateOnly from, DateOnly to)
        => FromExpression(() => GetCbraReportStaffSummary(from, to));
    public IQueryable<CBRAReportTotalsByBroadcaster> GetCbraReportTotalsByBroadcaster(DateOnly from, DateOnly to)
        => FromExpression(() => GetCbraReportTotalsByBroadcaster(from, to));
    public IQueryable<CBRAReportTotalsByProgram> GetCbraReportTotalsByProgram(DateOnly from, DateOnly to)
        => FromExpression(() => GetCbraReportTotalsByProgram(from, to));
    public IQueryable<CBRAReportTotalExcerpts> GetCbraReportTotalExcerpts(DateOnly from, DateOnly to)
        => FromExpression(() => GetCbraReportTotalExcerpts(from, to));
    public IQueryable<CBRAReportTotalEntries> GetCbraReportTotalEntries(DateOnly from, DateOnly to)
        => FromExpression(() => GetCbraReportTotalEntries(from, to));
    #endregion

    #region Reports
    public DbSet<Folder> Folders => Set<Folder>();
    public DbSet<FolderContent> FolderContents => Set<FolderContent>();
    public DbSet<Filter> Filters => Set<Filter>();
    public DbSet<ChartTemplate> ChartTemplates => Set<ChartTemplate>();
    public DbSet<ReportTemplate> ReportTemplates => Set<ReportTemplate>();
    public DbSet<ReportTemplateChartTemplate> ReportTemplateChartTemplates => Set<ReportTemplateChartTemplate>();
    public DbSet<ReportSection> ReportSections => Set<ReportSection>();
    public DbSet<ReportSectionChartTemplate> ReportSectionChartTemplates => Set<ReportSectionChartTemplate>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ReportInstance> ReportInstances => Set<ReportInstance>();
    public DbSet<ReportInstanceContent> ReportInstanceContents => Set<ReportInstanceContent>();
    public DbSet<ReportInstanceChart> ReportInstanceCharts => Set<ReportInstanceChart>();
    public DbSet<ReportInstanceLinkGrant> ReportInstanceLinkGrants => Set<ReportInstanceLinkGrant>();
    public DbSet<UserReport> UserReports => Set<UserReport>();
    public DbSet<UserReportInstance> UserReportInstances => Set<UserReportInstance>();
    public DbSet<ReportAIResult> ReportAIResults => Set<ReportAIResult>();
    public DbSet<ReportAITest> ReportAITests => Set<ReportAITest>();

    public DbSet<AVOverviewSection> AVOverviewSections => Set<AVOverviewSection>();
    public DbSet<AVOverviewSectionItem> AVOverviewSectionItems => Set<AVOverviewSectionItem>();
    public DbSet<AVOverviewInstance> AVOverviewInstances => Set<AVOverviewInstance>();
    public DbSet<AVOverviewTemplate> AVOverviewTemplates => Set<AVOverviewTemplate>();
    public DbSet<AVOverviewTemplateSection> AVOverviewTemplateSections => Set<AVOverviewTemplateSection>();
    public DbSet<AVOverviewTemplateSectionItem> AVOverviewTemplateSectionItems => Set<AVOverviewTemplateSectionItem>();
    public DbSet<UserAVOverview> UserAVOverviews => Set<UserAVOverview>();
    public DbSet<UserAVOverviewInstance> UserAVOverviewInstances => Set<UserAVOverviewInstance>();

    public DbSet<EventSchedule> EventSchedules => Set<EventSchedule>();
    public DbSet<LLM> LLM => Set<LLM>();
    #endregion

    #region Automation
    public DbSet<AutomationProfile> AutomationProfiles => Set<AutomationProfile>();
    public DbSet<AutomationRun> AutomationRuns => Set<AutomationRun>();
    public DbSet<AutomationRunLog> AutomationRunLogs => Set<AutomationRunLog>();
    #endregion

    #region Notifications
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationInstance> NotificationInstances => Set<NotificationInstance>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<UserContentNotification> UserContentNotifications => Set<UserContentNotification>();

    public DbSet<LiveSource> LiveSources => Set<LiveSource>();
    public DbSet<LiveEvent> LiveEvents => Set<LiveEvent>();
    public DbSet<LiveTranscript> LiveTranscripts => Set<LiveTranscript>();
    public DbSet<LiveKeywordGroup> LiveKeywordGroups => Set<LiveKeywordGroup>();
    public DbSet<LiveKeywordAlert> LiveKeywordAlerts => Set<LiveKeywordAlert>();
    #endregion

    #region Products
    public DbSet<Product> Products => Set<Product>();
    public DbSet<UserProduct> UserProducts => Set<UserProduct>();
    #endregion

    #endregion

    #region MediaAnalytics
    public DbSet<MediaAnalytics> MediaAnalyticsInfo => Set<MediaAnalytics>();
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a TNOContext object, initializes with specified parameters.
    /// </summary>
    /// <param name="logger"></param>
    protected TNOContext(ILogger<TNOContext> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Creates a new instance of a TNOContext object, initializes with specified parameters.
    /// </summary>
    /// <param name="options"></param>
    /// <param name="httpContextAccessor"></param>
    /// <param name="serializerOptions"></param>
    /// <param name="logger"></param>
    /// <param name="topicScoreOptions"></param>
    public TNOContext(DbContextOptions<TNOContext> options, IHttpContextAccessor? httpContextAccessor = null, IOptions<JsonSerializerOptions>? serializerOptions = null, ILogger<TNOContext>? logger = null, IOptions<TopicScoreOptions>? topicScoreOptions = null)
      : base(options)
    {
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
        _serializerOptions = serializerOptions?.Value;
        _topicScoreOptions = topicScoreOptions?.Value ?? new TopicScoreOptions();
    }
    #endregion

    #region Methods

    /// <summary>
    /// Configures the DbContext with the specified options.
    /// </summary>
    /// <param name="optionsBuilder"></param>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.EnableSensitiveDataLogging();
        }

        // Only index requests saved in a committed transaction are sent.
        optionsBuilder.AddInterceptors(TransactionInterceptor);
        base.OnConfiguring(optionsBuilder);
    }

    /// <summary>
    /// Apply all the configuration settings to the model.
    /// </summary>
    /// <param name="modelBuilder"></param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyAllConfigurations(typeof(ContentConfiguration), this);

        modelBuilder.HasDbFunction(typeof(TNOContext)
            .GetMethod(nameof(GetCbraReportStaffSummary), new[] { typeof(DateOnly), typeof(DateOnly) })!)
            .HasName("fn_cbra_report_staff_summary");
        modelBuilder.HasDbFunction(typeof(TNOContext)
            .GetMethod(nameof(GetCbraReportTotalEntries), new[] { typeof(DateOnly), typeof(DateOnly) })!)
            .HasName("fn_cbra_report_total_entries");
        modelBuilder.HasDbFunction(typeof(TNOContext)
            .GetMethod(nameof(GetCbraReportTotalExcerpts), new[] { typeof(DateOnly), typeof(DateOnly) })!)
            .HasName("fn_cbra_report_total_excerpts");
        modelBuilder.HasDbFunction(typeof(TNOContext)
            .GetMethod(nameof(GetCbraReportTotalsByBroadcaster), new[] { typeof(DateOnly), typeof(DateOnly) })!)
            .HasName("fn_cbra_report_totals_by_broadcaster");
        modelBuilder.HasDbFunction(typeof(TNOContext)
            .GetMethod(nameof(GetCbraReportTotalsByProgram), new[] { typeof(DateOnly), typeof(DateOnly) })!)
            .HasName("fn_cbra_report_totals_by_program");

        modelBuilder.Entity<CBRAReportStaffSummary>().HasNoKey().ToView(null);
        modelBuilder.Entity<CBRAReportTotalEntries>().HasNoKey().ToView(null);
        modelBuilder.Entity<CBRAReportTotalExcerpts>().HasNoKey().ToView(null);
        modelBuilder.Entity<CBRAReportTotalsByBroadcaster>().HasNoKey().ToView(null);
        modelBuilder.Entity<CBRAReportTotalsByProgram>().HasNoKey().ToView(null);
    }

    /// <summary>
    /// Save the entities with who created them or updated them.
    /// </summary>
    /// <returns></returns>
    public override int SaveChanges()
    {
        // Derived values are recalculated before audit columns are stamped, so the rows they
        // touch are stamped too.
        RecalculateTopicScores();
        RecordFieldOwnership();
        CollectAnalysisRequests();

        // get entries that are being Added or Updated
        var modifiedEntries = ChangeTracker.Entries()
                .Where(x => x.State == EntityState.Added || x.State == EntityState.Modified);

        var user = _httpContextAccessor?.HttpContext?.User;
        foreach (var entry in modifiedEntries)
        {
            if (entry.Entity is AuditColumns entity)
            {
                if (entry.State == EntityState.Added)
                {
                    entity.OnAdded(user);
                }
                else if (entry.State != EntityState.Deleted)
                {
                    this.OnUpdate(entry, user);
                }
            }
        }

        // Projection revisions change with the change they follow; open a transaction when the
        // caller has not.
        if (_pendingIndexRequests.Count == 0 || this.Database.CurrentTransaction != null)
        {
            var saved = base.SaveChanges();
            RecordIndexRequests();
            RecordAnalysisRequests();
            return saved;
        }

        using var transaction = this.Database.BeginTransaction();
        var result = base.SaveChanges();
        RecordIndexRequests();
        RecordAnalysisRequests();
        transaction.Commit();
        return result;
    }

    /// <summary>
    /// Wrap the save changes in a transaction for rollback.
    /// </summary>
    /// <returns></returns>
    public int CommitTransaction()
    {
        using var transaction = Database.BeginTransaction();
        try
        {
            var result = SaveChanges();
            transaction.Commit();
            return result;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            foreach (var entry in ex.Entries)
            {
                var metadataName = entry.Metadata.Name;
                var dbValues = entry.GetDatabaseValues();
                var currentValues = entry.CurrentValues;
                var originalValues = entry.OriginalValues;
                var sb = new StringBuilder();

                foreach (var property in currentValues.Properties)
                {
                    var dbValue = dbValues?[property];
                    var currentValue = currentValues[property];
                    var originalValue = originalValues[property];

                    if (dbValue?.ToString() != originalValue?.ToString() ||
                        dbValue?.ToString() != currentValue?.ToString())
                    {
                        sb.Append($"[{property.Name} - Current: {currentValue}; DB: {dbValue}; Original: {originalValue}]");
                    }
                }

                _logger?.LogError("{metadataName}: {sb}", metadataName, sb);
            }
            throw;
        }
        catch (DbUpdateException)
        {
            transaction.Rollback();
            throw;
        }
    }

    /// <summary>
    /// Deserialize the specified 'json' to the specified type of 'T'.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="json"></param>
    /// <returns></returns>
    public T? Deserialize<T>(string json)
    {
        return JsonSerializer.Deserialize<T>(json, _serializerOptions);
    }

    /// <summary>
    /// Serialize the specified 'item'.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="item"></param>
    /// <returns></returns>
    public string Serialize<T>(T item)
    {
        return JsonSerializer.Serialize(item, _serializerOptions);
    }
    #endregion
}
