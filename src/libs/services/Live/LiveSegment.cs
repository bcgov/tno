namespace TNO.Services.Live;

/// <summary>
/// LiveSegment record, an audio segment of a live event.
/// </summary>
/// <param name="Sequence">The number the capture device gave the segment (consecutive while it streams without interruption).</param>
/// <param name="DurationMs">The segment's length.</param>
/// <param name="ReceivedOn">When the API received it.</param>
public record LiveSegment(long Sequence, long DurationMs, DateTime ReceivedOn);
