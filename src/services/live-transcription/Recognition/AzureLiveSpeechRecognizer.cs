using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.Extensions.Logging;

namespace TNO.Services.LiveTranscription.Recognition;

/// <summary>
/// AzureLiveSpeechRecognizer class, continuous recognition with Azure Speech.
/// </summary>
public class AzureLiveSpeechRecognizer : ILiveSpeechRecognizer
{
    #region Variables
    private readonly PushAudioInputStream _stream;
    private readonly AudioConfig _audioConfig;
    private readonly SpeechRecognizer _recognizer;
    private readonly ILogger _logger;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    #endregion

    #region Events
    public event Func<RecognizedSpeech, Task>? Recognizing;
    public event Func<RecognizedSpeech, Task>? Recognized;
    public event Func<string, Task>? Failed;
    #endregion

    #region Constructors
    public AzureLiveSpeechRecognizer(string key, string region, string language, ILogger logger)
    {
        _logger = logger;
        var config = SpeechConfig.FromSubscription(key, region);
        config.SpeechRecognitionLanguage = language;
        config.OutputFormat = OutputFormat.Detailed;
        _stream = AudioInputStream.CreatePushStream(AudioStreamFormat.GetWaveFormatPCM(16000, 16, 1));
        _audioConfig = AudioConfig.FromStreamInput(_stream);
        _recognizer = new SpeechRecognizer(config, _audioConfig);

        // Offsets and durations are in 100-nanosecond ticks.
        _recognizer.Recognizing += async (s, e) =>
        {
            if (String.IsNullOrWhiteSpace(e.Result.Text) || Recognizing == null) return;
            await Recognizing.Invoke(new RecognizedSpeech(e.Result.Text, e.Result.OffsetInTicks / 10000, (long)e.Result.Duration.TotalMilliseconds, null));
        };
        _recognizer.Recognized += async (s, e) =>
        {
            if (e.Result.Reason != ResultReason.RecognizedSpeech || String.IsNullOrWhiteSpace(e.Result.Text) || Recognized == null) return;
            float? confidence = null;
            var best = e.Result.Best()?.FirstOrDefault();
            if (best != null) confidence = (float)best.Confidence;
            await Recognized.Invoke(new RecognizedSpeech(e.Result.Text, e.Result.OffsetInTicks / 10000, (long)e.Result.Duration.TotalMilliseconds, confidence));
        };
        _recognizer.Canceled += async (s, e) =>
        {
            if (e.Reason == CancellationReason.EndOfStream) return;
            _logger.LogError("Azure Speech cancelled: {reason} {code} {details}", e.Reason, e.ErrorCode, e.ErrorDetails);
            if (Failed != null) await Failed.Invoke($"{e.ErrorCode}: {e.ErrorDetails}");
        };
        _recognizer.SessionStopped += (s, e) => _stopped.TrySetResult();
    }
    #endregion

    #region Methods
    public Task StartAsync() => _recognizer.StartContinuousRecognitionAsync();

    public void Write(byte[] buffer, int count)
    {
        if (count == buffer.Length) _stream.Write(buffer);
        else _stream.Write(buffer, count);
    }

    public async Task StopAsync()
    {
        _stream.Close();
        // Wait for the recognizer to finish the audio already pushed, then stop it.
        await Task.WhenAny(_stopped.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        await _recognizer.StopContinuousRecognitionAsync();
    }

    public ValueTask DisposeAsync()
    {
        _recognizer.Dispose();
        _audioConfig.Dispose();
        _stream.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
    #endregion
}
