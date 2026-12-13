using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.Services.Analysis;

var builder = WebApplication.CreateBuilder(args);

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

// ---------- Options ----------
builder.Services.Configure<MatchingOptions>(builder.Configuration.GetSection(MatchingOptions.SectionName));
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.SectionName));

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
builder.Services.AddHttpContextAccessor();

builder.Services.AddCors(options =>
{
    // Development only: Expo web / dev clients. Native apps don't use CORS.
    options.AddPolicy("Development", policy => policy
        .AllowAnyOrigin()
        .AllowAnyHeader()
        .AllowAnyMethod());
});

// ---------- Analysis tickets ----------
// The ticket carries the temporary AI analysis between "analyze" and "publish"; nothing is stored in SQL.
// DEPLOYMENT: the Data Protection key ring must be shared by all instances and survive restarts
// (e.g. persisted to Blob Storage), otherwise tickets issued before a restart or on another instance are rejected.
builder.Services.AddDataProtection().SetApplicationName("Reunio.Api");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IAnalysisTicketService, AnalysisTicketService>();

// ---------- Services ----------
// TODO: register the implementations as they are written, e.g.
//   builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
//   builder.Services.AddScoped<IPostService, PostService>();
//   builder.Services.AddScoped<IPostAnalysisService, PostAnalysisService>();
//   builder.Services.AddScoped<IPostPublishingService, PostPublishingService>();
//   builder.Services.AddScoped<ICommentService, CommentService>();
//   builder.Services.AddScoped<INotificationService, NotificationService>();
//   builder.Services.AddScoped<IOrganizationService, OrganizationService>();
//   builder.Services.AddScoped<IMapService, MapService>();
//   builder.Services.AddScoped<PostMapper>();
//   builder.Services.AddScoped<IUserService, UserService>();
//   builder.Services.AddSingleton<IBlobStorageService, AzureBlobStorageService>();
//   builder.Services.AddHttpClient<IAIClient, AzureOpenAIClient>();

var app = builder.Build();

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

app.Run();
