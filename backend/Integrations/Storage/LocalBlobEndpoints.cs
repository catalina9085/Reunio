namespace Reunio.Api.Integrations.Storage;

/// <summary>
/// The one endpoint that serves the files of <see cref="LocalFileBlobStorage"/> (development only: Program.cs maps
/// it only when that storage is registered). The URL is the credential, exactly like an Azure SAS URL: it carries a
/// signed, expiring token, which is why the endpoint is anonymous (image views can't send a bearer token).
/// A bad, forged or expired token and a missing file all look the same: 404.
/// </summary>
public static class LocalBlobEndpoints
{
    public static IEndpointRouteBuilder MapLocalBlobEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
                $"{LocalFileBlobStorage.ReadRoute}/{{token}}",
                (string token, LocalFileBlobStorage storage, HttpContext httpContext) =>
                {
                    var blob = storage.OpenReadByToken(token);
                    if (blob is null)
                    {
                        return Results.NotFound();
                    }

                    httpContext.Response.Headers.XContentTypeOptions = "nosniff";
                    httpContext.Response.Headers.CacheControl = "private, max-age=60";
                    return Results.File(blob.Value.Content, blob.Value.ContentType);
                })
            .AllowAnonymous()
            .ExcludeFromDescription();

        return endpoints;
    }
}
