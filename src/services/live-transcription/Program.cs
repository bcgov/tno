namespace TNO.Services.LiveTranscription;

/// <summary>
/// Program static class, runs the live-transcription service.
/// </summary>
public static class Program
{
    /// <summary>
    /// Run the live-transcription service console program.
    /// </summary>
    /// <param name="args"></param>
    /// <returns></returns>
    public static Task<int> Main(string[] args)
    {
        var program = new LiveTranscriptionService(args);
        return program.RunAsync();
    }
}
