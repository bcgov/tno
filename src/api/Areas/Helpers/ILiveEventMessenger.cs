using TNO.API.Models.Live;
using TNO.Entities;

namespace TNO.API.Areas.Helpers;

/// <summary>
/// ILiveEventMessenger interface, sends Live Events messages to Kafka and to browsers.
/// </summary>
public interface ILiveEventMessenger
{
    /// <summary>
    /// The SignalR group of browsers following a live event.
    /// </summary>
    static string RoomName(int liveEventId) => $"live-event-{liveEventId}";

    /// <summary>
    /// Tell the live-transcription service the event started or stopped, and tell browsers it changed.
    /// </summary>
    Task SendEventChangedAsync(LiveEvent liveEvent, bool started, bool stopped);

    /// <summary>
    /// Send a final transcript line to the browsers following the event.
    /// </summary>
    Task SendTranscriptAsync(LiveTranscriptModel transcript);

    /// <summary>
    /// Send the partial text of the line being recognized to the browsers following the event.
    /// </summary>
    Task SendInterimAsync(LiveTranscriptModel transcript);

    /// <summary>
    /// Request the alert's notification, and tell the group's subscribers in the browser.
    /// </summary>
    Task SendAlertAsync(LiveKeywordAlert alert);
}
