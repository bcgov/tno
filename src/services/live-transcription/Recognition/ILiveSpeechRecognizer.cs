namespace TNO.Services.LiveTranscription.Recognition;

/// <summary>
/// ILiveSpeechRecognizer interface, continuous speech recognition of 16 kHz, 16-bit, mono PCM audio.
/// </summary>
public interface ILiveSpeechRecognizer : IAsyncDisposable
{
    /// <summary>
    /// Raised with the partial text of the phrase being recognized.
    /// </summary>
    event Func<RecognizedSpeech, Task>? Recognizing;

    /// <summary>
    /// Raised with the final text of a phrase.
    /// </summary>
    event Func<RecognizedSpeech, Task>? Recognized;

    /// <summary>
    /// Raised when recognition fails; the session restarts the recognizer.
    /// </summary>
    event Func<string, Task>? Failed;

    /// <summary>
    /// Start recognizing.
    /// </summary>
    Task StartAsync();

    /// <summary>
    /// Push audio.
    /// </summary>
    void Write(byte[] buffer, int count);

    /// <summary>
    /// Finish the audio pushed so far, raise its last results, and stop.
    /// </summary>
    Task StopAsync();
}
