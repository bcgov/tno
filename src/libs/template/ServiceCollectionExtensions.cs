using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RazorEngineCore;
using TNO.AI;
using TNO.TemplateEngine.Config;

namespace TNO.TemplateEngine;

/// <summary>
/// ServiceCollectionExtensions static class, provides extension methods for IServiceCollection.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Add the template engine to dependency injection service provider.
    /// </summary>
    /// <param name="services"></param>
    /// <returns></returns>
    public static IServiceCollection AddTemplateEngine(this IServiceCollection services, IConfiguration config)
    {
        // Hosts with result storage register their own store first.
        services.TryAddScoped<IReportAIResultStore, NoReportAIResultStore>();
        services.TryAddScoped<IReportEvidenceProvider, NoReportEvidenceProvider>();
        return services
            .Configure<ChartsOptions>(config.GetSection("Charts"))
            .Configure<TemplateOptions>(config.GetSection("Reporting"))
            .Configure<AzureOptions>(config.GetSection("Azure"))
            .AddLocalAgentHttpClient()
            .AddScoped<IRazorEngine, RazorEngine>()
            .AddScoped<ITemplateEngine<Models.Notifications.NotificationEngineContentModel>, TemplateEngine<Models.Notifications.NotificationEngineContentModel>>()
            .AddScoped<ITemplateEngine<Models.Notifications.NotificationEngineLiveAlertModel>, TemplateEngine<Models.Notifications.NotificationEngineLiveAlertModel>>()
            .AddScoped<ITemplateEngine<Models.Reports.ReportEngineContentModel>, TemplateEngine<Models.Reports.ReportEngineContentModel>>()
            .AddScoped<ITemplateEngine<Models.Reports.ReportEngineAVOverviewModel>, TemplateEngine<Models.Reports.ReportEngineAVOverviewModel>>()
            .AddScoped<ITemplateEngine<Models.Reports.ChartEngineContentModel>, TemplateEngine<Models.Reports.ChartEngineContentModel>>()
            .AddScoped<ITemplateEngine<Models.Reports.ReportEngineDataModel<dynamic>>, TemplateEngine<Models.Reports.ReportEngineDataModel<dynamic>>>()
            .AddScoped<INotificationEngine, NotificationEngine>()
            .AddScoped<IReportEngine, ReportEngine>()
            .AddScoped<IAIAgentClient, AIAgentClient>()
            .AddScoped<ILocalAgentClient, OpenCodeAgentClient>()
            .AddScoped<IAIAgentService, AIAgentService>();
    }

    /// <summary>
    /// Add the template engine to dependency injection service provider.
    /// </summary>
    /// <param name="services"></param>
    /// <returns></returns>
    public static IServiceCollection AddTemplateEngineSingleton(this IServiceCollection services, IConfiguration config)
    {
        // Hosts with result storage register their own store first.
        services.TryAddSingleton<IReportAIResultStore, NoReportAIResultStore>();
        services.TryAddSingleton<IReportEvidenceProvider, NoReportEvidenceProvider>();
        return services
            .Configure<ChartsOptions>(config.GetSection("Charts"))
            .Configure<TemplateOptions>(config.GetSection("Reporting"))
            .Configure<AzureOptions>(config.GetSection("Azure"))
            .AddLocalAgentHttpClient()
            .AddSingleton<IRazorEngine, RazorEngine>()
            .AddSingleton<ITemplateEngine<Models.Notifications.NotificationEngineContentModel>, TemplateEngine<Models.Notifications.NotificationEngineContentModel>>()
            .AddSingleton<ITemplateEngine<Models.Notifications.NotificationEngineLiveAlertModel>, TemplateEngine<Models.Notifications.NotificationEngineLiveAlertModel>>()
            .AddSingleton<ITemplateEngine<Models.Reports.ReportEngineContentModel>, TemplateEngine<Models.Reports.ReportEngineContentModel>>()
            .AddSingleton<ITemplateEngine<Models.Reports.ReportEngineAVOverviewModel>, TemplateEngine<Models.Reports.ReportEngineAVOverviewModel>>()
            .AddSingleton<ITemplateEngine<Models.Reports.ChartEngineContentModel>, TemplateEngine<Models.Reports.ChartEngineContentModel>>()
            .AddSingleton<ITemplateEngine<Models.Reports.ReportEngineDataModel<dynamic>>, TemplateEngine<Models.Reports.ReportEngineDataModel<dynamic>>>()
            .AddSingleton<INotificationEngine, NotificationEngine>()
            .AddSingleton<IReportEngine, ReportEngine>()
            .AddSingleton<IAIAgentClient, AIAgentClient>()
            .AddSingleton<ILocalAgentClient, OpenCodeAgentClient>()
            .AddSingleton<IAIAgentService, AIAgentService>();
    }

    /// <summary>
    /// Add the named HttpClient the local AI agent client uses.
    /// It has no timeout of its own; each chat message has its own deadline.
    /// </summary>
    /// <param name="services"></param>
    /// <returns></returns>
    private static IServiceCollection AddLocalAgentHttpClient(this IServiceCollection services)
    {
        services.AddHttpClient(OpenCodeAgentClient.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan);
        return services;
    }
}
