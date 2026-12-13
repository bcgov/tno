using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TNO.Services.LiveTranscription.Config;

namespace TNO.Services.LiveTranscription.Recognition;

/// <summary>
/// LiveSpeechRecognizerFactory class, creates the speech recognizer the service is configured to use.
/// </summary>
public class LiveSpeechRecognizerFactory
{
    private readonly LiveTranscriptionOptions _options;
    private readonly ILoggerFactory _loggerFactory;

    public LiveSpeechRecognizerFactory(IOptions<LiveTranscriptionOptions> options, ILoggerFactory loggerFactory)
    {
        _options = options.Value;
        _loggerFactory = loggerFactory;
    }

    /// <summary>
    /// Create a recognizer for the language.
    /// </summary>
    /// <param name="language"></param>
    /// <returns></returns>
    public ILiveSpeechRecognizer Create(string language)
    {
        if (String.Equals(_options.Recognizer, "Vosk", StringComparison.OrdinalIgnoreCase))
            return new VoskLiveSpeechRecognizer(_options.VoskModelPath, _loggerFactory.CreateLogger<VoskLiveSpeechRecognizer>());

        if (String.IsNullOrWhiteSpace(_options.AzureCognitiveServicesKey) || String.IsNullOrWhiteSpace(_options.AzureRegion))
            throw new InvalidOperationException("Azure Speech is not configured (Service:AzureCognitiveServicesKey, Service:AzureRegion)");
        return new AzureLiveSpeechRecognizer(_options.AzureCognitiveServicesKey, _options.AzureRegion, language, _loggerFactory.CreateLogger<AzureLiveSpeechRecognizer>());
    }
}
