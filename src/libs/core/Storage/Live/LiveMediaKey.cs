namespace TNO.Core.Storage.Live;

/// <summary>
/// LiveMediaKey static class, builds the keys of live event objects. Keys are only ever built from numbers.
/// </summary>
public static class LiveMediaKey
{
    public static string EventPrefix(int eventId) => $"{eventId}/";

    public static string Segment(int eventId, long sequence) => $"{eventId}/{sequence}.ts";

    public static string Playlist(int eventId) => $"{eventId}/index.m3u8";

    public static string Recording(int eventId) => $"{eventId}/recording.m4a";
}
