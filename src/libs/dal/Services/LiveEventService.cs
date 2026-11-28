using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TNO.Core.Live;
using TNO.Entities;
using TNO.Models.Filters;
using TNO.Entities.Models;

namespace TNO.DAL.Services;

/// <summary>
/// LiveEventService class, provides a service to manage live events and their transcripts.
/// </summary>
public class LiveEventService : BaseService<LiveEvent, int>, ILiveEventService
{
    #region Constructors
    public LiveEventService(TNOContext dbContext, ClaimsPrincipal principal, IServiceProvider serviceProvider, ILogger<LiveEventService> logger) : base(dbContext, principal, serviceProvider, logger)
    {
    }
    #endregion

    #region Methods
    private IQueryable<LiveEvent> QueryWithDetails()
    {
        return this.Context.LiveEvents
            .Include(e => e.LiveSource)
            .Include(e => e.Source)
            .Include(e => e.MediaType)
            .Include(e => e.License);
    }

    public override LiveEvent? FindById(int id)
    {
        return QueryWithDetails().FirstOrDefault(e => e.Id == id);
    }

    public IEnumerable<LiveEvent> FindAll(LiveEventStatus[]? statuses = null)
    {
        var query = QueryWithDetails().AsNoTracking();
        if (statuses?.Any() == true) query = query.Where(e => statuses.Contains(e.Status));
        return query
            .OrderByDescending(e => e.Status == LiveEventStatus.Live)
            .ThenByDescending(e => e.ScheduledStartOn ?? e.StartedOn ?? e.CreatedOn)
            .ToArray();
    }

    public IPaged<LiveEvent> Find(LiveEventFilter filter)
    {
        var query = QueryWithDetails().AsNoTracking();
        if (!String.IsNullOrWhiteSpace(filter.Name))
            query = query.Where(e => EF.Functions.ILike(e.Name, $"%{filter.Name.Trim()}%"));
        if (filter.Status.Length > 0)
            query = query.Where(e => filter.Status.Contains(e.Status));
        if (filter.LiveSourceId.HasValue)
            query = query.Where(e => e.LiveSourceId == filter.LiveSourceId);

        var total = query.Count();

        // The table's columns, mapped to entity properties; anything else keeps the default order.
        var sort = filter.Sort.FirstOrDefault()?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var desc = sort?.Length > 1 && sort[1].Equals("desc", StringComparison.OrdinalIgnoreCase);
        query = sort?[0].ToLower() switch
        {
            "name" => desc ? query.OrderByDescending(e => e.Name) : query.OrderBy(e => e.Name),
            "status" => desc ? query.OrderByDescending(e => e.Status) : query.OrderBy(e => e.Status),
            "scheduledstarton" => desc ? query.OrderByDescending(e => e.ScheduledStartOn) : query.OrderBy(e => e.ScheduledStartOn),
            "livesourcename" => desc ? query.OrderByDescending(e => e.LiveSource!.Name) : query.OrderBy(e => e.LiveSource!.Name),
            _ => query.OrderByDescending(e => e.Status == LiveEventStatus.Live)
                .ThenByDescending(e => e.ScheduledStartOn ?? e.StartedOn ?? e.CreatedOn),
        };
        if (sort != null) query = ((IOrderedQueryable<LiveEvent>)query).ThenByDescending(e => e.Id);

        var page = filter.Page is > 0 ? filter.Page.Value : 1;
        var quantity = filter.Quantity is > 0 ? Math.Min(filter.Quantity.Value, 500) : 20;
        var items = query.Skip((page - 1) * quantity).Take(quantity).ToArray();
        return new Paged<LiveEvent>(items, page, quantity, total);
    }

    public IEnumerable<LiveEvent> FindForSubscriber(DateTime now)
    {
        return QueryWithDetails()
            .AsNoTracking()
            .Where(e => e.IsEnabled
                && (e.Status == LiveEventStatus.Live
                    || e.Status == LiveEventStatus.Scheduled
                    || (e.Status == LiveEventStatus.Ended && e.ReplayUntil != null && e.ReplayUntil > now)))
            .OrderByDescending(e => e.Status == LiveEventStatus.Live)
            .ThenBy(e => e.Status)
            .ThenByDescending(e => e.StartedOn ?? e.ScheduledStartOn)
            .ToArray();
    }

    public LiveEvent? FindLiveForSource(int liveSourceId)
    {
        return this.Context.LiveEvents
            .AsNoTracking()
            .FirstOrDefault(e => e.LiveSourceId == liveSourceId && e.Status == LiveEventStatus.Live);
    }

    public LiveEvent Start(int id, int replayDays)
    {
        var liveEvent = this.Context.LiveEvents.FirstOrDefault(e => e.Id == id) ?? throw new KeyNotFoundException($"Live event '{id}' does not exist");
        if (liveEvent.Status != LiveEventStatus.Scheduled) throw new InvalidOperationException("Only a scheduled event can be started");
        if (!liveEvent.IsEnabled) throw new InvalidOperationException("The event is disabled");
        if (liveEvent.SourceId == null || liveEvent.MediaTypeId == null || liveEvent.LicenseId == null)
            throw new InvalidOperationException("Set the source, media type and license before starting the event");
        if (this.Context.LiveEvents.Any(e => e.LiveSourceId == liveEvent.LiveSourceId && e.Status == LiveEventStatus.Live))
            throw new InvalidOperationException("The live source is already streaming another live event");

        liveEvent.Status = LiveEventStatus.Live;
        liveEvent.StartedOn = DateTime.UtcNow;
        liveEvent.EndedOn = null;
        liveEvent.EndReason = "";
        liveEvent.ReplayUntil = DateTime.UtcNow.AddDays(Math.Max(0, replayDays));
        this.Context.SaveChanges();
        return FindById(id)!;
    }

    public LiveEvent Stop(int id, string reason)
    {
        var liveEvent = this.Context.LiveEvents.FirstOrDefault(e => e.Id == id) ?? throw new KeyNotFoundException($"Live event '{id}' does not exist");
        if (liveEvent.Status != LiveEventStatus.Live) return FindById(id)!;

        var now = DateTime.UtcNow;
        liveEvent.Status = LiveEventStatus.Ended;
        liveEvent.EndedOn = now;
        liveEvent.EndReason = reason;
        // Replay is measured from the end of the event.
        if (liveEvent.ReplayUntil != null && liveEvent.StartedOn != null)
            liveEvent.ReplayUntil = now.Add(liveEvent.ReplayUntil.Value - liveEvent.StartedOn.Value);
        this.Context.SaveChanges();
        return FindById(id)!;
    }

    public IEnumerable<LiveTranscript> FindTranscripts(int liveEventId, int? afterSequence = null, int? limit = null)
    {
        var query = this.Context.LiveTranscripts
            .AsNoTracking()
            .Where(t => t.LiveEventId == liveEventId);
        if (afterSequence.HasValue) query = query.Where(t => t.Sequence > afterSequence.Value);
        query = query.OrderBy(t => t.Sequence);
        if (limit.HasValue) query = query.Take(limit.Value);
        return query.ToArray();
    }

    public (LiveTranscript Transcript, IEnumerable<LiveKeywordAlert> Alerts) AddTranscript(LiveTranscript transcript, int excerptLines = 2)
    {
        var liveEvent = this.Context.LiveEvents.AsNoTracking().FirstOrDefault(e => e.Id == transcript.LiveEventId)
            ?? throw new KeyNotFoundException($"Live event '{transcript.LiveEventId}' does not exist");

        var previous = this.Context.LiveTranscripts
            .AsNoTracking()
            .Where(t => t.LiveEventId == transcript.LiveEventId)
            .OrderByDescending(t => t.Sequence)
            .Take(Math.Max(1, excerptLines))
            .ToArray()
            .Reverse()
            .ToArray();
        transcript.Sequence = (previous.LastOrDefault()?.Sequence ?? 0) + 1;
        this.Context.LiveTranscripts.Add(transcript);
        this.Context.SaveChanges();

        var alerts = new List<LiveKeywordAlert>();
        if (liveEvent.Status != LiveEventStatus.Live) return (transcript, alerts);

        // Match the line together with the one before it, so a phrase can span two lines.
        var window = String.Join(" ", previous.TakeLast(1).Select(t => t.Text).Append(transcript.Text));
        var alerted = this.Context.LiveKeywordAlerts
            .Where(a => a.LiveEventId == transcript.LiveEventId)
            .Select(a => a.LiveKeywordGroupId)
            .ToHashSet();
        var groups = this.Context.LiveKeywordGroups
            .AsNoTracking()
            .Where(g => g.IsEnabled && !alerted.Contains(g.Id))
            .Select(g => new { g.Id, g.Keywords })
            .ToArray();
        var matches = LiveKeywordMatcher.Match(window, groups.Select(g => (g.Id, (IEnumerable<string>)g.Keywords)));
        var excerpt = String.Join(" ", previous.Select(t => t.Text).Append(transcript.Text));

        foreach (var match in matches)
        {
            var alert = new LiveKeywordAlert(match.GroupId, transcript.LiveEventId, transcript.Id, match.Keyword, LiveKeywordMatcher.Excerpt(excerpt, match.Keyword));
            this.Context.LiveKeywordAlerts.Add(alert);
            try
            {
                this.Context.SaveChanges();
                alerts.Add(alert);
            }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("23505") == true)
            {
                // Another line already alerted this group for this event.
                this.Context.Entry(alert).State = EntityState.Detached;
            }
        }
        return (transcript, alerts);
    }

    public LiveEvent UpdateContent(int id, long contentId)
    {
        var liveEvent = this.Context.LiveEvents.FirstOrDefault(e => e.Id == id) ?? throw new KeyNotFoundException($"Live event '{id}' does not exist");
        liveEvent.ContentId = contentId;
        this.Context.SaveChanges();
        return FindById(id)!;
    }
    #endregion
}
