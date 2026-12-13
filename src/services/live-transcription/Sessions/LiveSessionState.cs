using TNO.Services.Live;

namespace TNO.Services.LiveTranscription.Sessions;

/// <summary>
/// LiveSessionState class, what is saved beside an event's segments so a restarted service can continue its playlists.
/// </summary>
public class LiveSessionState
{
    /// <summary>
    /// get/set - Every segment of the event, in order.
    /// </summary>
    public List<LiveSegment> Segments { get; set; } = new();
}
