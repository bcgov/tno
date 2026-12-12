using Microsoft.Extensions.DependencyInjection;
using TNO.Core.Storage.Live;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services.LiveTranscription.Config;
using TNO.Services.LiveTranscription.Recognition;
using TNO.Services.Runners;

namespace TNO.Services.LiveTranscription;

/// <summary>
/// LiveTranscriptionService class, transcribes live events as their audio arrives.
/// </summary>
public class LiveTranscriptionService : KafkaConsumerService
{
    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveTranscriptionService object, initializes with specified parameters.
    /// </summary>
    /// <param name="args"></param>
    public LiveTranscriptionService(string[] args) : base(args)
    {
    }
    #endregion

    #region Methods
    /// <summary>
    /// Configure dependency injection.
    /// </summary>
    /// <param name="services"></param>
    /// <returns></returns>
    protected override IServiceCollection ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);
        services
            .Configure<LiveTranscriptionOptions>(this.Configuration.GetSection("Service"))
            .AddTransient<IKafkaListener<string, LiveAudioRequestModel>, KafkaListener<string, LiveAudioRequestModel>>()
            .AddSingleton<LiveSpeechRecognizerFactory>()
            .AddLiveMediaStore(this.Configuration)
            .AddSingleton<IServiceManager, LiveTranscriptionManager>();
        return services;
    }
    #endregion
}
