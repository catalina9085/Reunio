using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.Integrations.AI;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Services;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;
using DevelopmentAI = Reunio.Api.Integrations.AI.FakeAIClient;

namespace Reunio.Api.Tests;

/// <summary>
/// The application's container, built the way Program.cs builds it (same registration methods, same strict
/// provider options). Nothing here connects to a database or to Azure: the DbContext is registered but never opened.
/// </summary>
public sealed class DependencyInjectionTests : IDisposable
{
    private readonly string _contentRoot = Path.Combine(Path.GetTempPath(), "reunio-di-tests-" + Guid.NewGuid().ToString("N"));

    public DependencyInjectionTests() => Directory.CreateDirectory(_contentRoot);

    public void Dispose() => Directory.Delete(_contentRoot, recursive: true);

    private WebApplicationBuilder NewBuilder(string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environment,
            ContentRootPath = _contentRoot,
        });

        builder.Host.UseStrictDependencyInjection();
        builder.Services.AddControllers().AddApplicationPart(typeof(ReunioDbContext).Assembly);
        builder.Services.AddDbContext<ReunioDbContext>(options =>
            options.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=ReunioDiTests_NeverOpened;Trusted_Connection=True"));
        return builder;
    }

    /// <summary>Program.cs' registrations for the environment.</summary>
    private WebApplication BuildApp(string environment, Action<IServiceCollection>? change = null)
    {
        var builder = NewBuilder(environment);
        builder.Services.AddReunioApplicationServices(builder.Configuration);
        builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);
        change?.Invoke(builder.Services);
        return builder.Build();
    }

    // ---------- Development ----------

    [Fact]
    public async Task The_application_provider_builds_in_development_with_strict_validation()
    {
        await using var app = BuildApp(Environments.Development);

        Assert.NotNull(app.Services);
    }

    [Fact]
    public async Task Development_uses_the_local_storage_and_the_fake_ai()
    {
        await using var app = BuildApp(Environments.Development);

        var blobs = app.Services.GetRequiredService<IBlobStorageService>();
        var ai = app.Services.GetRequiredService<IAIClient>();

        Assert.IsType<LocalFileBlobStorage>(blobs);
        Assert.Same(blobs, app.Services.GetRequiredService<LocalFileBlobStorage>()); // one instance, two ways to ask
        Assert.IsType<DevelopmentAI>(ai);
    }

    [Fact]
    public async Task The_local_storage_root_is_resolved_against_the_content_root()
    {
        await using var app = BuildApp(Environments.Development);

        var root = app.Services.GetRequiredService<IOptions<LocalStorageOptions>>().Value.RootPath;

        Assert.Equal(Path.Combine(_contentRoot, "App_Data", "blobs"), root); // backend/App_Data/blobs, which is git-ignored
    }

    [Fact]
    public async Task Every_registered_application_service_can_be_resolved()
    {
        await using var app = BuildApp(Environments.Development);
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;

        Assert.IsType<CurrentUserService>(services.GetRequiredService<ICurrentUserService>());
        Assert.IsType<PostPublishingService>(services.GetRequiredService<IPostPublishingService>());
        Assert.IsType<OrganizationService>(services.GetRequiredService<IOrganizationService>());
        Assert.IsType<PostAnalysisService>(services.GetRequiredService<IPostAnalysisService>());
        Assert.IsType<PostService>(services.GetRequiredService<IPostService>());
        Assert.IsType<CommentService>(services.GetRequiredService<ICommentService>());
        Assert.IsType<NotificationService>(services.GetRequiredService<INotificationService>());
        Assert.IsType<MapService>(services.GetRequiredService<IMapService>());
        Assert.IsType<UserService>(services.GetRequiredService<IUserService>());
        Assert.NotNull(services.GetRequiredService<PostMapper>());
        Assert.IsType<AnalysisTicketService>(services.GetRequiredService<IAnalysisTicketService>());
        Assert.Same(TimeProvider.System, services.GetRequiredService<TimeProvider>());
        Assert.NotNull(services.GetRequiredService<IHttpContextAccessor>());
        Assert.NotNull(services.GetRequiredService<IOptions<MatchingOptions>>().Value);
        Assert.NotNull(services.GetRequiredService<IOptions<StorageOptions>>().Value);
        Assert.NotNull(services.GetRequiredService<IOptions<FakeAIOptions>>().Value);
    }

    [Fact]
    public async Task The_ticket_service_and_the_blob_storage_are_shared_and_the_user_services_are_per_request()
    {
        await using var app = BuildApp(Environments.Development);

        using var first = app.Services.CreateScope();
        using var second = app.Services.CreateScope();

        Assert.Same(first.ServiceProvider.GetRequiredService<IAnalysisTicketService>(),
            second.ServiceProvider.GetRequiredService<IAnalysisTicketService>());
        Assert.Same(first.ServiceProvider.GetRequiredService<IBlobStorageService>(),
            second.ServiceProvider.GetRequiredService<IBlobStorageService>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<ICurrentUserService>(),
            second.ServiceProvider.GetRequiredService<ICurrentUserService>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IUserService>(),
            second.ServiceProvider.GetRequiredService<IUserService>());
    }

    [Fact]
    public async Task Scoped_services_cannot_be_resolved_from_the_root_provider()
    {
        await using var app = BuildApp(Environments.Development);

        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ICurrentUserService>());
    }

    // ---------- Production and other environments ----------

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    [InlineData("")]
    public void Other_environments_refuse_to_register_the_fakes(string environment)
    {
        var services = new ServiceCollection();
        var host = new TestHostEnvironment { EnvironmentName = environment, ContentRootPath = _contentRoot };

        var exception = Assert.Throws<InvalidOperationException>(
            () => services.AddReunioIntegrations(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), host));

        Assert.Contains("Development-only", exception.Message);
        Assert.Empty(services); // not even partially registered
    }

    [Fact]
    public void Production_startup_fails_instead_of_silently_using_the_fakes()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => BuildApp(Environments.Production));

        Assert.Contains("Production", exception.Message);
        Assert.Contains("Azure", exception.Message);
    }

    [Fact]
    public void The_application_services_alone_register_no_blob_storage_and_no_ai()
    {
        var builder = NewBuilder(Environments.Production);
        builder.Services.AddReunioApplicationServices(builder.Configuration);

        Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(IBlobStorageService));
        Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(IAIClient));
        Assert.DoesNotContain(builder.Services, d => d.ImplementationType == typeof(LocalFileBlobStorage));
        Assert.DoesNotContain(builder.Services, d => d.ImplementationType == typeof(DevelopmentAI));

        // And a container without them does not start: PostPublishingService needs the storage.
        var failure = Assert.ThrowsAny<Exception>(() => builder.Build());
        Assert.Contains("IBlobStorageService", failure.ToString());
    }

    [Fact]
    public async Task A_production_like_container_accepts_its_own_replacements_without_touching_the_services()
    {
        // What the tests (and later the Azure registrations) do: the real application services + other integrations.
        var blobs = new FakeBlobStorage();
        var ai = new FakeAIClient(); // the test double of TestSupport, not the development fake
        var builder = NewBuilder(Environments.Production);
        builder.Services.AddReunioApplicationServices(builder.Configuration);
        builder.Services.AddSingleton<IBlobStorageService>(blobs);
        builder.Services.AddSingleton<IAIClient>(ai);

        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();

        Assert.IsType<PostPublishingService>(scope.ServiceProvider.GetRequiredService<IPostPublishingService>());
        Assert.Same(blobs, app.Services.GetRequiredService<IBlobStorageService>());
        Assert.Same(ai, app.Services.GetRequiredService<IAIClient>());
        Assert.DoesNotContain(builder.Services, d => d.ImplementationType == typeof(LocalFileBlobStorage));
    }

    [Fact]
    public void A_registered_service_with_a_missing_dependency_stops_the_application_from_building()
    {
        var failure = Assert.ThrowsAny<Exception>(() => BuildApp(Environments.Development,
            services => services.AddScoped<NeedsSomethingNobodyRegistered>()));

        Assert.Contains(nameof(NeedsSomethingNobodyRegistered), failure.ToString());
    }

    [Fact]
    public void A_singleton_that_captures_a_scoped_service_stops_the_application_from_building()
    {
        var failure = Assert.ThrowsAny<Exception>(() => BuildApp(Environments.Development,
            services => services.AddSingleton<SingletonCapturingScoped>()));

        Assert.Contains(nameof(SingletonCapturingScoped), failure.ToString());
    }

    private sealed class NeedsSomethingNobodyRegistered(IDisposable missing)
    {
        public IDisposable Missing { get; } = missing;
    }

    private sealed class SingletonCapturingScoped(ICurrentUserService scoped)
    {
        public ICurrentUserService Scoped { get; } = scoped;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = string.Empty;
        public string ApplicationName { get; set; } = "Reunio.Api.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    // ---------- Controllers ----------

    [Fact]
    public async Task No_controller_is_waiting_on_an_unimplemented_service()
    {
        await using var app = BuildApp(Environments.Development);

        var gaps = StartupValidation.FindControllerDependencyGaps(app.Services);

        Assert.Empty(StartupValidation.PendingServices);
        Assert.Empty(gaps);
        app.Services.ValidateControllerDependencies(app.Logger); // must not throw
    }

    [Fact]
    public void No_service_is_left_pending()
    {
        Assert.DoesNotContain(typeof(IOrganizationService), StartupValidation.PendingServices);
        Assert.DoesNotContain(typeof(IPostAnalysisService), StartupValidation.PendingServices);
        Assert.DoesNotContain(typeof(IPostService), StartupValidation.PendingServices);
        Assert.DoesNotContain(typeof(ICommentService), StartupValidation.PendingServices);
        Assert.DoesNotContain(typeof(INotificationService), StartupValidation.PendingServices);
        Assert.DoesNotContain(typeof(IMapService), StartupValidation.PendingServices);
        Assert.DoesNotContain(typeof(IUserService), StartupValidation.PendingServices);
        Assert.Empty(StartupValidation.PendingServices);
    }

    [Fact]
    public async Task The_comment_service_is_registered_as_a_scoped_service()
    {
        var builder = NewBuilder(Environments.Development);
        builder.Services.AddReunioApplicationServices(builder.Configuration);

        var registration = Assert.Single(builder.Services, descriptor => descriptor.ServiceType == typeof(ICommentService));
        Assert.Equal(typeof(CommentService), registration.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);

        builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);
        await using var app = builder.Build();
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ICommentService>());

        using var scope = app.Services.CreateScope();
        var first = scope.ServiceProvider.GetRequiredService<ICommentService>();
        Assert.IsType<CommentService>(first);
        Assert.Same(first, scope.ServiceProvider.GetRequiredService<ICommentService>());
        using var other = app.Services.CreateScope();
        Assert.NotSame(first, other.ServiceProvider.GetRequiredService<ICommentService>());
    }

    [Fact]
    public async Task The_map_service_is_registered_as_a_scoped_service()
    {
        var builder = NewBuilder(Environments.Development);
        builder.Services.AddReunioApplicationServices(builder.Configuration);

        var registration = Assert.Single(builder.Services, descriptor => descriptor.ServiceType == typeof(IMapService));
        Assert.Equal(typeof(MapService), registration.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);

        builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);
        await using var app = builder.Build();
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<IMapService>());

        using var scope = app.Services.CreateScope();
        var first = scope.ServiceProvider.GetRequiredService<IMapService>();
        Assert.IsType<MapService>(first);
        Assert.Same(first, scope.ServiceProvider.GetRequiredService<IMapService>());
        using var other = app.Services.CreateScope();
        Assert.NotSame(first, other.ServiceProvider.GetRequiredService<IMapService>());
    }

    [Fact]
    public async Task The_map_controller_is_created_by_the_real_container_with_the_real_map_service()
    {
        await using var app = BuildApp(Environments.Development);
        using var scope = app.Services.CreateScope();

        var controller = ActivatorUtilities.CreateInstance<Reunio.Api.Controllers.MapController>(scope.ServiceProvider);

        Assert.NotNull(controller);
        Assert.DoesNotContain(
            StartupValidation.FindControllerDependencyGaps(app.Services),
            gap => gap.Controller == typeof(Reunio.Api.Controllers.MapController));
    }

    [Fact]
    public async Task The_user_service_is_registered_as_a_scoped_service()
    {
        var builder = NewBuilder(Environments.Development);
        builder.Services.AddReunioApplicationServices(builder.Configuration);

        var registration = Assert.Single(builder.Services, descriptor => descriptor.ServiceType == typeof(IUserService));
        Assert.Equal(typeof(UserService), registration.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);

        builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);
        await using var app = builder.Build();
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<IUserService>());

        using var scope = app.Services.CreateScope();
        var first = scope.ServiceProvider.GetRequiredService<IUserService>();
        Assert.IsType<UserService>(first);
        Assert.Same(first, scope.ServiceProvider.GetRequiredService<IUserService>());
        using var other = app.Services.CreateScope();
        Assert.NotSame(first, other.ServiceProvider.GetRequiredService<IUserService>());
    }

    [Fact]
    public async Task The_users_controller_is_created_by_the_real_container_with_the_real_user_service()
    {
        await using var app = BuildApp(Environments.Development);
        using var scope = app.Services.CreateScope();

        var controller = ActivatorUtilities.CreateInstance<Reunio.Api.Controllers.UsersController>(scope.ServiceProvider);

        Assert.NotNull(controller);
        Assert.DoesNotContain(
            StartupValidation.FindControllerDependencyGaps(app.Services),
            gap => gap.Controller == typeof(Reunio.Api.Controllers.UsersController));
    }

    [Fact]
    public async Task Removing_the_user_service_makes_startup_fail_because_it_is_no_longer_pending()
    {
        await using var app = BuildApp(Environments.Development, services => services.RemoveAll<IUserService>());

        var failure = Assert.Throws<InvalidOperationException>(() => app.Services.ValidateControllerDependencies(app.Logger));

        Assert.Contains("UsersController", failure.Message);
        Assert.Contains(nameof(IUserService), failure.Message);
    }

    [Fact]
    public async Task Removing_the_map_service_makes_startup_fail_because_it_is_no_longer_pending()
    {
        await using var app = BuildApp(Environments.Development, services => services.RemoveAll<IMapService>());

        var failure = Assert.Throws<InvalidOperationException>(() => app.Services.ValidateControllerDependencies(app.Logger));

        Assert.Contains("MapController", failure.Message);
        Assert.Contains(nameof(IMapService), failure.Message);
    }

    [Fact]
    public async Task The_notification_service_is_registered_as_a_scoped_service()
    {
        var builder = NewBuilder(Environments.Development);
        builder.Services.AddReunioApplicationServices(builder.Configuration);

        var registration = Assert.Single(builder.Services, descriptor => descriptor.ServiceType == typeof(INotificationService));
        Assert.Equal(typeof(NotificationService), registration.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);

        builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);
        await using var app = builder.Build();
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<INotificationService>());

        using var scope = app.Services.CreateScope();
        var first = scope.ServiceProvider.GetRequiredService<INotificationService>();
        Assert.IsType<NotificationService>(first);
        Assert.Same(first, scope.ServiceProvider.GetRequiredService<INotificationService>());
        using var other = app.Services.CreateScope();
        Assert.NotSame(first, other.ServiceProvider.GetRequiredService<INotificationService>());
    }

    [Fact]
    public async Task The_notifications_controller_is_created_by_the_real_container_with_the_real_notification_service()
    {
        await using var app = BuildApp(Environments.Development);
        using var scope = app.Services.CreateScope();

        var controller = ActivatorUtilities.CreateInstance<Reunio.Api.Controllers.NotificationsController>(scope.ServiceProvider);

        Assert.NotNull(controller);
        Assert.DoesNotContain(
            StartupValidation.FindControllerDependencyGaps(app.Services),
            gap => gap.Controller == typeof(Reunio.Api.Controllers.NotificationsController));
    }

    [Fact]
    public async Task Removing_the_notification_service_makes_startup_fail_because_it_is_no_longer_pending()
    {
        await using var app = BuildApp(Environments.Development, services => services.RemoveAll<INotificationService>());

        var failure = Assert.Throws<InvalidOperationException>(() => app.Services.ValidateControllerDependencies(app.Logger));

        Assert.Contains("NotificationsController", failure.Message);
        Assert.Contains(nameof(INotificationService), failure.Message);
    }

    [Fact]
    public async Task The_comments_controller_is_created_by_the_real_container_with_the_real_comment_service()
    {
        await using var app = BuildApp(Environments.Development);
        using var scope = app.Services.CreateScope();

        var controller = ActivatorUtilities.CreateInstance<Reunio.Api.Controllers.CommentsController>(scope.ServiceProvider);

        Assert.NotNull(controller);
        Assert.DoesNotContain(
            StartupValidation.FindControllerDependencyGaps(app.Services),
            gap => gap.Controller == typeof(Reunio.Api.Controllers.CommentsController));
    }

    [Fact]
    public async Task Removing_the_comment_service_makes_startup_fail_because_it_is_no_longer_pending()
    {
        // Strict validation is intact: a controller dependency that is neither registered nor pending stops startup.
        await using var app = BuildApp(Environments.Development, services => services.RemoveAll<ICommentService>());

        var failure = Assert.Throws<InvalidOperationException>(() => app.Services.ValidateControllerDependencies(app.Logger));

        Assert.Contains("CommentsController", failure.Message);
        Assert.Contains(nameof(ICommentService), failure.Message);
    }

    [Fact]
    public async Task The_post_service_is_registered_as_a_scoped_service()
    {
        var builder = NewBuilder(Environments.Development);
        builder.Services.AddReunioApplicationServices(builder.Configuration);

        var registration = Assert.Single(builder.Services, descriptor => descriptor.ServiceType == typeof(IPostService));
        Assert.Equal(typeof(PostService), registration.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);

        // A scoped service can't be resolved from the root provider (strict scope validation is on).
        builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);
        await using var app = builder.Build();
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<IPostService>());

        using var scope = app.Services.CreateScope();
        var first = scope.ServiceProvider.GetRequiredService<IPostService>();
        Assert.Same(first, scope.ServiceProvider.GetRequiredService<IPostService>());
        using var other = app.Services.CreateScope();
        Assert.NotSame(first, other.ServiceProvider.GetRequiredService<IPostService>());
    }

    [Fact]
    public async Task Every_controller_has_what_it_needs_except_for_the_services_that_are_still_pending()
    {
        await using var app = BuildApp(Environments.Development);

        var gaps = StartupValidation.FindControllerDependencyGaps(app.Services);

        Assert.DoesNotContain(gaps, gap => gap.Controller == typeof(Reunio.Api.Controllers.OrganizationsController));
        Assert.DoesNotContain(gaps, gap => gap.Controller == typeof(Reunio.Api.Controllers.PostsController));
        Assert.DoesNotContain(gaps, gap => gap.Controller == typeof(Reunio.Api.Controllers.CommentsController));
        Assert.DoesNotContain(gaps, gap => gap.Controller == typeof(Reunio.Api.Controllers.NotificationsController));
        Assert.DoesNotContain(gaps, gap => gap.Controller == typeof(Reunio.Api.Controllers.MapController));
        Assert.DoesNotContain(gaps, gap => gap.Controller == typeof(Reunio.Api.Controllers.UsersController));
        Assert.Empty(gaps);
    }

    [Fact]
    public async Task The_posts_controller_is_created_by_the_real_container_with_the_real_post_service()
    {
        await using var app = BuildApp(Environments.Development);
        using var scope = app.Services.CreateScope();

        // What MVC does for every request: build the controller from the request scope.
        var controller = ActivatorUtilities.CreateInstance<Reunio.Api.Controllers.PostsController>(scope.ServiceProvider);

        Assert.NotNull(controller);
    }

    [Fact]
    public void Production_like_containers_still_need_their_own_ai_and_storage_for_the_analysis_service()
    {
        // PostAnalysisService needs IAIClient and IBlobStorageService: the application services alone must not start
        // without them, and must not smuggle in the development fakes.
        var builder = NewBuilder(Environments.Production);
        builder.Services.AddReunioApplicationServices(builder.Configuration);
        builder.Services.AddSingleton<IBlobStorageService>(new FakeBlobStorage()); // storage only, no AI

        var failure = Assert.ThrowsAny<Exception>(() => builder.Build());

        Assert.Contains("IAIClient", failure.ToString());
    }

    [Fact]
    public async Task A_pending_entry_that_has_been_registered_since_must_be_removed_from_the_list()
    {
        await using var app = BuildApp(Environments.Development);
        var isService = app.Services.GetRequiredService<IServiceProviderIsService>();

        Assert.All(StartupValidation.PendingServices, pending =>
            Assert.False(isService.IsService(pending), $"{pending.Name} is registered: delete it from StartupValidation.PendingServices."));
    }

    [Fact]
    public async Task A_controller_dependency_that_is_neither_registered_nor_pending_stops_startup()
    {
        await using var app = BuildApp(Environments.Development, services => services.RemoveAll<ICurrentUserService>());

        var failure = Assert.Throws<InvalidOperationException>(() => app.Services.ValidateControllerDependencies(app.Logger));

        Assert.Contains("PostsController", failure.Message);
        Assert.Contains(nameof(ICurrentUserService), failure.Message);
    }
}
