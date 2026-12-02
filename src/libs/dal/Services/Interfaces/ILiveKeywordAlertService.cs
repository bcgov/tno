using TNO.Entities;

namespace TNO.DAL.Services;

public interface ILiveKeywordAlertService : IBaseService<LiveKeywordAlert, long>
{
    /// <summary>
    /// The alert with its group, the group's notification and template, and the event.
    /// </summary>
    LiveKeywordAlert? FindWithDetails(long id);

    /// <summary>
    /// The alerts of an event, for the groups the user owns or is subscribed to.
    /// </summary>
    IEnumerable<LiveKeywordAlert> FindForEvent(int liveEventId, int userId);

    /// <summary>
    /// The most recent alerts of a keyword group, with their event, newest first.
    /// </summary>
    IEnumerable<LiveKeywordAlert> FindForGroup(int liveKeywordGroupId, int quantity);
}
