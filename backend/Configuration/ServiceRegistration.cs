using Microsoft.AspNetCore.DataProtection;
using Reunio.Api.Integrations.AI;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Services;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Configuration;

/// <summary>
/// Dependency injection of the application. Split in two so tests can use the real application services with
/// their own fakes: <see cref="AddReunioApplicationServices"/> never decides anything per environment, and
/// <see cref="AddReunioIntegrations"/> is the single place that chooses the Blob Storage and AI implementations.
/// Only services that really exist are registered; the rest are listed in <see cref="StartupValidation.PendingServices"/>.
/// </summary>
public static class ServiceRegistration
{
    public static IServiceCollection AddReunioApplicationServices(
        this IServiceCollection services, IConfiguration configuration)
    {
        // ---------- Options ----------
        services.Configure<MatchingOptions>(configuration.GetSection(MatchingOptions.SectionName));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));

        // ---------- Infrastructure ----------
        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);

        // The ticket carries the temporary AI analysis between "analyze" and "publish"; nothing is stored in SQL.
        // DEPLOYMENT: the Data Protection key ring must be shared by all instances and survive restarts
        // (e.g. persisted to Blob Storage), otherwise tickets issued before a restart or on another instance are rejected.
        services.AddDataProtection().SetApplicationName("Reunio.Api");
        services.AddSingleton<IAnalysisTicketService, AnalysisTicketService>();

        // ---------- Application services ----------
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IPostPublishingService, PostPublishingService>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        // Needs IAIClient and IBlobStorageService, which AddReunioIntegrations provides (like PostPublishingService).
        services.AddScoped<IPostAnalysisService, PostAnalysisService>();
        services.AddScoped<PostMapper>();
        // Feed, details, my posts, saved posts, edit, resolve, save/unsave and report. Needs PostMapper (blob read URLs).
        services.AddScoped<IPostService, PostService>();

        // Comments of a post: chronological list and add. Needs PostMapper (the author's photo read URL).
        // Also writes an Activity notification for the post's owner when that comment is someone else's.
        services.AddScoped<ICommentService, CommentService>();

        // List, unread count, mark read. Possible-match rows are inserted by PostPublishingService; activity rows
        // by CommentService. Needs PostMapper (the posts on each notification).
        services.AddScoped<INotificationService, NotificationService>();

        // Markers in the visible map area. Needs PostMapper (blur and photo read URLs).
        services.AddScoped<IMapService, MapService>();

        // Own profile: read, edit (display name and photo), notification preferences, and account
        // deletion by anonymization. Needs PostMapper (the profile photo read URL) and IBlobStorageService.
        services.AddScoped<IUserService, UserService>();

        return services;
    }

    /// <summary>
    /// Blob Storage and AI. Development gets the local, offline implementations. Every other environment fails at
    /// startup until the real (Azure) implementations exist and are registered here: a fake must never be used
    /// silently in production.
    /// </summary>
    public static IServiceCollection AddReunioIntegrations(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                $"No Blob Storage or AI implementation is configured for the '{environment.EnvironmentName}' environment. " +
                "The local file storage and the fake AI are Development-only, and the Azure implementations are not " +
                "available yet. Register them in ServiceRegistration.AddReunioIntegrations.");
        }

        services.AddOptions<LocalStorageOptions>()
            .Bind(configuration.GetSection(LocalStorageOptions.SectionName))
            .PostConfigure<IHostEnvironment>((options, host) =>
            {
                if (!Path.IsPathRooted(options.RootPath))
                {
                    options.RootPath = Path.GetFullPath(options.RootPath, host.ContentRootPath);
                }
            });

        services.AddSingleton<LocalFileBlobStorage>();
        services.AddSingleton<IBlobStorageService>(provider => provider.GetRequiredService<LocalFileBlobStorage>());

        services.AddOptions<FakeAIOptions>().Bind(configuration.GetSection(FakeAIOptions.SectionName));
        services.AddSingleton<IAIClient, FakeAIClient>();

        return services;
    }

    /// <summary>
    /// Fail at startup, not on the first request: every registered service must be constructible from the
    /// container, and a scoped service must not be captured by a singleton.
    /// </summary>
    public static IHostBuilder UseStrictDependencyInjection(this IHostBuilder host) =>
        host.UseDefaultServiceProvider(options =>
        {
            options.ValidateScopes = true;
            options.ValidateOnBuild = true;
        });
}
