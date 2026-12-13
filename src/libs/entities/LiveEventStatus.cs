namespace TNO.Entities;

/// <summary>
/// LiveEventStatus enum, provides the lifecycle states of a live event.
/// </summary>
public enum LiveEventStatus
{
    /// <summary>
    /// Defined, and optionally scheduled, but not started.
    /// </summary>
    Scheduled = 0,

    /// <summary>
    /// Started; audio is accepted, stored and transcribed.
    /// </summary>
    Live = 1,

    /// <summary>
    /// Stopped by an editor or by the live-transcription service.
    /// </summary>
    Ended = 2,

    /// <summary>
    /// Will not take place.
    /// </summary>
    Cancelled = 3,
}
