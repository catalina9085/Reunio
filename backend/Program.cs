using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.Data.Seeding;
using Reunio.Api.Integrations.Storage;

var builder = WebApplication.CreateBuilder(args);

// Missing or mis-scoped dependencies fail at startup (in every environment), not on the first request.
builder.Host.UseStrictDependencyInjection();

// ---------- Database (Azure SQL) ----------
builder.Services.AddDbContext<ReunioDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("ReunioDb"),
        // Azure SQL drops connections occasionally. Publishing runs its transaction inside the execution strategy.
        sql => sql.EnableRetryOnFailure()));

// ---------- Authentication: access tokens issued by Microsoft Entra External ID ----------
// Authority: https://<subdomain>.ciamlogin.com/<tenant-id>/v2.0   Audience: the API's client id.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var azure = builder.Configuration.GetSection("AzureAd");
        options.Authority = azure["Authority"];
        options.Audience = azure["Audience"];
    });

// Every endpoint requires a signed-in user unless it opts out with [AllowAnonymous].
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// ---------- API ----------
builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        // Enums travel as strings ("Lost", "Found", "NGO", ...) and JSON is camelCase, matching mobile/src/types.
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    });

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddCors(options =>
{
    // Development only: Expo web / dev clients. Native apps don't use CORS.
    options.AddPolicy("Development", policy => policy
        .AllowAnyOrigin()
        .AllowAnyHeader()
        .AllowAnyMethod());
});

// ---------- Application services, options, Data Protection (analysis tickets), Blob Storage and AI ----------
// See ServiceRegistration. Services without an implementation yet (IPostService, ICommentService, ...) are listed
// in StartupValidation.PendingServices, and their controllers fail per request until they are written
// (PostsController also needs IPostService, so POST /api/posts/analyze answers only once that exists).
// Blob Storage / AI: Development uses the local file storage and the fake AI; any other environment refuses to
// start until the Azure implementations are registered (the fakes are never used silently).
builder.Services.AddReunioApplicationServices(builder.Configuration);
builder.Services.AddReunioIntegrations(builder.Configuration, builder.Environment);

var app = builder.Build();

app.Services.ValidateControllerDependencies(app.Logger);

// Development only (a no-op in any other environment): sample organizations, inserted once, never duplicated.
await DevelopmentDataSeeder.SeedAsync(app.Services, app.Environment, app.Logger);

if (app.Services.GetService<LocalFileBlobStorage>() is not null)
{
    app.Logger.LogWarning("Development: photos are stored on the local disk and the AI is a fake. No Azure service is used.");
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseCors("Development");
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Serves the local development photos (registered only in Development; see LocalBlobEndpoints).
if (app.Services.GetService<LocalFileBlobStorage>() is not null)
{
    app.MapLocalBlobEndpoints();
}

app.Run();
