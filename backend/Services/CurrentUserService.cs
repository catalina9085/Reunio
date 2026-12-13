using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Services;

/// <summary>
/// Resolves the signed-in user. The ONLY source of identity is the authenticated principal of the current
/// request (an access token validated by the JWT bearer middleware): nothing the client sends in a body, query
/// string or header is ever treated as proof of who it is.
///
/// The token's stable identifier ("oid", else "sub" - the same claims Microsoft Entra External ID issues) is the
/// User.ExternalUserId. The first request of an identity creates its User row; two first requests racing each
/// other are resolved by the unique index on ExternalUserId (the loser re-reads the winner's row).
/// Anonymized (deleted) accounts are refused.
/// </summary>
public sealed class CurrentUserService(
    IHttpContextAccessor httpContextAccessor,
    ReunioDbContext db,
    TimeProvider time,
    ILogger<CurrentUserService> logger) : ICurrentUserService
{
    private const string UnidentifiedMessage = "The access token does not identify a user.";
    private const string DeletedMessage = "This account has been deleted.";
    private const string FallbackDisplayName = "Reunio user";

    // The claim types as they appear in the raw token and after ASP.NET's inbound claim mapping.
    private static readonly string[] ObjectIdClaimTypes =
        ["oid", "http://schemas.microsoft.com/identity/claims/objectidentifier"];

    private static readonly string[] SubjectClaimTypes = ["sub", ClaimTypes.NameIdentifier];
    private static readonly string[] NameClaimTypes = ["name", ClaimTypes.Name];
    private static readonly string[] GivenNameClaimTypes = ["given_name", ClaimTypes.GivenName];
    private static readonly string[] FamilyNameClaimTypes = ["family_name", ClaimTypes.Surname];
    private static readonly string[] EmailClaimTypes = ["email", ClaimTypes.Email, "emails"];

    // Resolved at most once per identity per request: every service of the request asks for the user.
    private (string ExternalUserId, Guid UserId)? _resolved;

    public async Task<Guid> GetUserIdAsync(CancellationToken cancellationToken)
    {
        var identity = ReadIdentity(httpContextAccessor.HttpContext?.User);

        if (_resolved is { } cached && cached.ExternalUserId == identity.ExternalUserId)
        {
            return cached.UserId;
        }

        var userId = await ResolveAsync(identity, cancellationToken);
        _resolved = (identity.ExternalUserId, userId);
        return userId;
    }

    private async Task<Guid> ResolveAsync(ExternalIdentity identity, CancellationToken cancellationToken)
    {
        var existing = await FindAsync(identity.ExternalUserId, cancellationToken);
        if (existing is not null)
        {
            return Accept(existing);
        }

        var user = new User
        {
            ExternalUserId = identity.ExternalUserId,
            DisplayName = identity.DisplayName,
            Email = identity.Email,
            CreatedAt = time.GetUtcNow(),
        };

        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueConstraintViolation())
        {
            // A concurrent first request created this identity's row between our read and our insert.
            // Forget our insert (it never reached the database) and use the winner's row.
            db.Entry(user).State = EntityState.Detached;

            var winner = await FindAsync(identity.ExternalUserId, cancellationToken);
            if (winner is null)
            {
                throw; // The violation was about something else: not ours to hide.
            }

            logger.LogInformation("The user was created by a concurrent request; using that row.");
            return Accept(winner);
        }

        logger.LogInformation("Created the local profile of a first-time user {UserId}.", user.Id);
        return user.Id;
    }

    private Task<UserLookup?> FindAsync(string externalUserId, CancellationToken cancellationToken) =>
        db.Users
            .AsNoTracking()
            .Where(user => user.ExternalUserId == externalUserId)
            .Select(user => new UserLookup(user.Id, user.DeletedAt))
            .FirstOrDefaultAsync(cancellationToken);

    private static Guid Accept(UserLookup user) =>
        user.DeletedAt is null ? user.Id : throw new ForbiddenException(DeletedMessage);

    // ---------- Claims ----------

    private static ExternalIdentity ReadIdentity(ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not { IsAuthenticated: true })
        {
            throw new UnauthorizedException(UnidentifiedMessage);
        }

        // "oid" is the same value in every app registration of the tenant; "sub" is the fallback.
        var externalUserId = SingleValue(principal, ObjectIdClaimTypes) ?? SingleValue(principal, SubjectClaimTypes);

        if (!IsValidExternalUserId(externalUserId))
        {
            throw new UnauthorizedException(UnidentifiedMessage);
        }

        return new ExternalIdentity(
            externalUserId!,
            DisplayNameOf(principal),
            EmailOf(principal));
    }

    /// <summary>
    /// The claim's value; null when absent. More than one DIFFERENT value for the same claim is ambiguous and
    /// is reported as an unusable identity (empty string), never "pick one".
    /// </summary>
    private static string? SingleValue(ClaimsPrincipal principal, string[] claimTypes)
    {
        var values = principal.Claims
            .Where(claim => claimTypes.Contains(claim.Type, StringComparer.Ordinal))
            .Select(claim => claim.Value.Trim())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Take(2)
            .ToList();

        return values.Count switch
        {
            0 => null,
            1 => values[0],
            _ => string.Empty,
        };
    }

    /// <summary>
    /// A conservative whitelist (GUIDs, base64url, dotted/@ ids). ':' is excluded on purpose: it keeps a token from
    /// ever claiming the "deleted:{id}" placeholder that User.Anonymize leaves behind.
    /// </summary>
    private static bool IsValidExternalUserId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > ValidationLimits.ExternalUserId)
        {
            return false;
        }

        return value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '@' or '=' or '+' or '/' or '~');
    }

    private static string DisplayNameOf(ClaimsPrincipal principal)
    {
        var candidate = SingleValue(principal, NameClaimTypes);

        if (string.IsNullOrEmpty(candidate))
        {
            candidate = string.Join(' ', new[]
            {
                SingleValue(principal, GivenNameClaimTypes),
                SingleValue(principal, FamilyNameClaimTypes),
            }.Where(part => !string.IsNullOrEmpty(part)));
        }

        if (string.IsNullOrEmpty(candidate) && EmailOf(principal) is { } email)
        {
            candidate = email[..email.IndexOf('@')];
        }

        var cleaned = Clean(candidate ?? string.Empty);
        return cleaned.Length >= ValidationLimits.DisplayNameMin ? cleaned : FallbackDisplayName;
    }

    private static string? EmailOf(ClaimsPrincipal principal)
    {
        var email = principal.Claims
            .Where(claim => EmailClaimTypes.Contains(claim.Type, StringComparer.Ordinal))
            .Select(claim => claim.Value.Trim())
            .FirstOrDefault(value =>
                value.Length is > 3 and <= ValidationLimits.Email
                && value.IndexOf('@') is > 0 and var at
                && at < value.Length - 1
                && !value.Any(char.IsWhiteSpace)
                && !value.Any(char.IsControl));

        return email;
    }

    /// <summary>Drops control characters, collapses whitespace and cuts to the column size.</summary>
    private static string Clean(string value)
    {
        var builder = new StringBuilder(value.Length);
        var previousWasSpace = true;

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                if (!previousWasSpace)
                {
                    builder.Append(' ');
                }

                previousWasSpace = true;
                continue;
            }

            builder.Append(character);
            previousWasSpace = false;
        }

        var text = builder.ToString().Trim();
        if (text.Length <= ValidationLimits.DisplayName)
        {
            return text;
        }

        var cut = text[..ValidationLimits.DisplayName];
        if (char.IsHighSurrogate(cut[^1]))
        {
            cut = cut[..^1]; // never leave half of an emoji behind
        }

        return cut.TrimEnd();
    }

    private sealed record ExternalIdentity(string ExternalUserId, string DisplayName, string? Email);

    private sealed record UserLookup(Guid Id, DateTimeOffset? DeletedAt);
}
