using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.Services.Interfaces;
using System.Text.Json.Serialization;

namespace Reunio.Api.Tests;

/// <summary>
/// The real API pipeline over real HTTP (Kestrel on a free local port), for the tests that need to see status codes,
/// headers and JSON: the same controllers, JSON options, model validation, exception handler, authorization fallback
/// policy and application registrations as Program.cs, on a LocalDB test database, with the development FakeAIClient
/// and LocalFileBlobStorage.
///
/// Only two things differ from Program.cs, and both exist only in the tests:
///  - Authentication. The real one validates Microsoft Entra tokens, which cannot be issued locally, so a test scheme
///    stands in: header "X-Test-Oid" signs in as that subject, "X-Test-No-Subject" signs in as an identity without
///    any subject claim, no header means anonymous. Nothing like it exists in the API project.
///  - IPostService. Its real implementation does not exist yet, but PostsController (which hosts POST /api/posts/analyze)
///    needs it to be constructed, so a stand-in that fails on any call is registered. Analyze never calls it.
/// </summary>
public sealed class TestApiHost : IAsyncDisposable
{
    public const string Scheme = "Test";
    public const string SubjectHeader = "X-Test-Oid";
    public const string NoSubjectHeader = "X-Test-No-Subject";

    private readonly WebApplication _app;

    private TestApiHost(WebApplication app, HttpClient client)
    {
        _app = app;
        Client = client;
    }

    public HttpClient Client { get; }

    public static async Task<TestApiHost> StartAsync(
        string connectionString, string sandbox, FakeAIMode aiMode = FakeAIMode.Deterministic)
    {
        Directory.CreateDirectory(sandbox);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
            ContentRootPath = sandbox,
        });

        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Host.UseStrictDependencyInjection();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LocalStorage:RootPath"] = Path.Combine(sandbox, "blobs"),
            ["LocalStorage:PublicBaseUrl"] = "http://localhost:5000",
            ["FakeAI:Mode"] = aiMode.ToString(),
        });

        builder.Services.AddDbContext<ReunioDbContext>(options =>
            options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));

        builder.Services.AddAuthentication(Scheme).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(Scheme, _ => { });
        builder.Services.AddAuthorization(options =>
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        builder.Services
            .AddControllers()
            .AddApplicationPart(typeof(ReunioDbContext).Assembly)
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();

        builder.Services.AddReunioApplicationServices(builder.Configuration);
        builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);
        builder.Services.Replace(ServiceDescriptor.Singleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider()));

        // See the class summary: a controller dependency without an implementation yet.
        builder.Services.AddScoped(_ => DispatchProxy.Create<IPostService, NotImplementedProxy>());

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapGet("/test/unauthorized", IResult () => throw new UnauthorizedException("The access token does not identify a user."))
            .AllowAnonymous();

        await app.StartAsync();

        var address = app.Urls.Single();
        return new TestApiHost(app, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) });
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    public sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.TryGetValue(SubjectHeader, out var subject))
            {
                return Task.FromResult(Success(new Claim("oid", subject.ToString()), new Claim("name", "Test person")));
            }

            if (Request.Headers.ContainsKey(NoSubjectHeader))
            {
                return Task.FromResult(Success(new Claim("name", "Nobody in particular")));
            }

            return Task.FromResult(AuthenticateResult.NoResult());
        }

        private AuthenticateResult Success(params Claim[] claims) =>
            AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name));
    }

    public class NotImplementedProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException($"IPostService.{targetMethod?.Name} has no implementation yet.");
    }
}
