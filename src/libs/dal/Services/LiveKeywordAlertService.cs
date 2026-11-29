using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TNO.Entities;

namespace TNO.DAL.Services;

/// <summary>
/// LiveKeywordAlertService class, provides a service to read live keyword alerts.
/// </summary>
public class LiveKeywordAlertService : BaseService<LiveKeywordAlert, long>, ILiveKeywordAlertService
{
    #region Constructors
    public LiveKeywordAlertService(TNOContext dbContext, ClaimsPrincipal principal, IServiceProvider serviceProvider, ILogger<LiveKeywordAlertService> logger) : base(dbContext, principal, serviceProvider, logger)
    {
    }
    #endregion

    #region Methods
    public LiveKeywordAlert? FindWithDetails(long id)
    {
        return this.Context.LiveKeywordAlerts
            .AsNoTracking()
            .Include(a => a.LiveEvent)
            .Include(a => a.LiveKeywordGroup).ThenInclude(g => g!.Notification).ThenInclude(n => n!.Template)
            .FirstOrDefault(a => a.Id == id);
    }

    public IEnumerable<LiveKeywordAlert> FindForEvent(int liveEventId, int userId)
    {
        return this.Context.LiveKeywordAlerts
            .AsNoTracking()
            .Include(a => a.LiveKeywordGroup)
            .Where(a => a.LiveEventId == liveEventId
                && (a.LiveKeywordGroup!.OwnerId == userId
                    || a.LiveKeywordGroup.Notification!.SubscribersManyToMany.Any(s => s.UserId == userId && s.IsSubscribed)))
            .OrderBy(a => a.Id)
            .ToArray();
    }

    public IEnumerable<LiveKeywordAlert> FindForGroup(int liveKeywordGroupId, int quantity)
    {
        return this.Context.LiveKeywordAlerts
            .AsNoTracking()
            .Include(a => a.LiveEvent)
            .Include(a => a.LiveKeywordGroup)
            .Where(a => a.LiveKeywordGroupId == liveKeywordGroupId)
            .OrderByDescending(a => a.Id)
            .Take(quantity)
            .ToArray();
    }
    #endregion
}
