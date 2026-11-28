using TNO.Models.Filters;
using TNO.Entities.Models;
using TNO.Entities;

namespace TNO.DAL.Services;

public interface ILiveEventService : IBaseService<LiveEvent, int>
{
    /// <summary>
    /// All live events, newest first.
    /// </summary>
    IEnumerable<LiveEvent> FindAll(LiveEventStatus[]? statuses = null);

    /// <summary>
    /// Find a page of live events that match the filter.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    IPaged<LiveEvent> Find(LiveEventFilter filter);

    /// <summary>
    /// The events a subscriber can see: live, upcoming, and ended events that can still be replayed.
    /// </summary>
    IEnumerable<LiveEvent> FindForSubscriber(DateTime now);

    /// <summary>
    /// The live event of the source, if one is live.
    /// </summary>
    LiveEvent? FindLiveForSource(int liveSourceId);

    /// <summary>
    /// Start the event. It must be scheduled, have a source, media type and license, and its live source must not be streaming another live event.
    /// </summary>
    LiveEvent Start(int id, int replayDays);

    /// <summary>
    /// End the event, if it is live.
    /// </summary>
    LiveEvent Stop(int id, string reason);

    /// <summary>
    /// The final transcript lines of the event, in order.
    /// </summary>
    IEnumerable<LiveTranscript> FindTranscripts(int liveEventId, int? afterSequence = null, int? limit = null);

    /// <summary>
    /// Add a final transcript line; its sequence follows the event's last line.
    /// Then match it against every enabled keyword group, and add an alert for each group that has not already alerted for this event.
    /// </summary>
    /// <returns>The line, and the alerts added.</returns>
    (LiveTranscript Transcript, IEnumerable<LiveKeywordAlert> Alerts) AddTranscript(LiveTranscript transcript, int excerptLines = 2);

    /// <summary>
    /// Set the content created from the event's recording.
    /// </summary>
    LiveEvent UpdateContent(int id, long contentId);
}
