using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TNO.Core.Storage.Configuration;

namespace TNO.Core.Storage.Live;

/// <summary>
/// LiveMediaServiceCollectionExtensions static class, registers the live media store.
/// </summary>
public static class LiveMediaServiceCollectionExtensions
{
    /// <summary>
    /// Register ILiveMediaStore: S3 when 'LiveMedia:S3' is configured (BucketName, ServiceUrl, AccessKey, SecretKey),
    /// otherwise the local folder in 'LiveMedia:FilePath'. The API and the live-transcription service must use the same store.
    /// </summary>
    /// <param name="services"></param>
    /// <param name="configuration"></param>
    /// <returns></returns>
    public static IServiceCollection AddLiveMediaStore(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LiveMediaOptions>(configuration.GetSection("LiveMedia"));

        var s3 = new S3Options();
        configuration.GetSection("LiveMedia:S3").Bind(s3);
        if (s3.IsS3Enabled)
            services.AddSingleton<ILiveMediaStore>(sp => new S3LiveMediaStore(s3, sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<LiveMediaOptions>>()));
        else
            services.AddSingleton<ILiveMediaStore, FileLiveMediaStore>();
        return services;
    }
}
