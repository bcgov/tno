using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Vosk;

namespace TNO.Services.LiveTranscription.Recognition;

/// <summary>
/// VoskLiveSpeechRecognizer class, continuous offline recognition with Vosk.
/// Used for local development, where there is no Azure Speech key.
/// </summary>
public class VoskLiveSpeechRecognizer : ILiveSpeechRecognizer
{
    #region Variables
    private const int SampleRate = 16000;
    private const int BytesPerMs = SampleRate * 2 / 1000;
    private static readonly object _modelLock = new();
    private static Model? _model;
    private static string? _modelPath;

    private readonly VoskRecognizer _recognizer;
    private readonly Channel<byte[]> _audio = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ILogger _logger;
    private Task? _worker;
    private long _bytes;
    private string _lastPartial = "";
    #endregion

    #region Events
    public event Func<RecognizedSpeech, Task>? Recognizing;
    public event Func<RecognizedSpeech, Task>? Recognized;
    public event Func<string, Task>? Failed;
    #endregion

    #region Constructors
    public VoskLiveSpeechRecognizer(string modelPath, ILogger logger)
    {
        _logger = logger;
        lock (_modelLock)
        {
            if (_model == null || _modelPath != modelPath)
            {
                Vosk.Vosk.SetLogLevel(-1);
                _model = new Model(modelPath);
                _modelPath = modelPath;
            }
        }
        _recognizer = new VoskRecognizer(_model, SampleRate);
        _recognizer.SetWords(true);
    }
    #endregion

    #region Methods
    public Task StartAsync()
    {
        _worker = Task.Run(RecognizeAsync);
        return Task.CompletedTask;
    }

    public void Write(byte[] buffer, int count)
    {
        var copy = new byte[count];
        Buffer.BlockCopy(buffer, 0, copy, 0, count);
        _audio.Writer.TryWrite(copy);
    }

    public async Task StopAsync()
    {
        _audio.Writer.TryComplete();
        if (_worker != null) await _worker;
    }

    private async Task RecognizeAsync()
    {
        try
        {
            await foreach (var chunk in _audio.Reader.ReadAllAsync())
            {
                var startOfChunk = _bytes;
                _bytes += chunk.Length;
                if (_recognizer.AcceptWaveform(chunk, chunk.Length))
                {
                    _lastPartial = "";
                    await RaiseFinalAsync(_recognizer.Result(), startOfChunk);
                }
                else
                {
                    var partial = JsonDocument.Parse(_recognizer.PartialResult()).RootElement.GetProperty("partial").GetString() ?? "";
                    if (!String.IsNullOrWhiteSpace(partial) && partial != _lastPartial && Recognizing != null)
                    {
                        _lastPartial = partial;
                        await Recognizing.Invoke(new RecognizedSpeech(partial, startOfChunk / BytesPerMs, 0, null));
                    }
                }
            }
            await RaiseFinalAsync(_recognizer.FinalResult(), _bytes);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Vosk recognition failed");
            if (Failed != null) await Failed.Invoke(ex.Message);
        }
    }

    private async Task RaiseFinalAsync(string json, long fallbackBytes)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
        if (String.IsNullOrWhiteSpace(text) || Recognized == null) return;

        long offsetMs = fallbackBytes / BytesPerMs;
        long durationMs = 0;
        float? confidence = null;
        if (root.TryGetProperty("result", out var words) && words.ValueKind == JsonValueKind.Array && words.GetArrayLength() > 0)
        {
            var first = words[0];
            var last = words[words.GetArrayLength() - 1];
            offsetMs = (long)(first.GetProperty("start").GetDouble() * 1000);
            durationMs = (long)(last.GetProperty("end").GetDouble() * 1000) - offsetMs;
            confidence = (float)words.EnumerateArray().Average(w => w.TryGetProperty("conf", out var c) ? c.GetDouble() : 1d);
        }
        await Recognized.Invoke(new RecognizedSpeech(text, offsetMs, durationMs, confidence));
    }

    public ValueTask DisposeAsync()
    {
        _audio.Writer.TryComplete();
        _recognizer.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
    #endregion
}
