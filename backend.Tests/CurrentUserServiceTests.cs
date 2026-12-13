using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.Models.Entities;
using Reunio.Api.Services;

namespace Reunio.Api.Tests;

/// <summary>
/// CurrentUserService on a REAL (temporary LocalDB) database, so the unique index on ExternalUserId, which the
/// concurrency rule relies on, is the real thing. Identities are built from claims only: no token, no Azure.
/// </summary>
public sealed class CurrentUserServiceTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>
{
    private readonly TestTime _time = new();

    // ---------- Helpers ----------

    private static string NewExternalId() => Guid.NewGuid().ToString();

    private static ClaimsPrincipal Principal(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, authenticationType: "TestBearer"));

    private static ClaimsPrincipal PrincipalWithOid(string oid, params Claim[] more) =>
        Principal([new Claim("oid", oid), .. more]);

    private sealed class StubAccessor(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private CurrentUserService ServiceFor(ReunioDbContext db, ClaimsPrincipal? principal, HttpContext? context = null)
    {
        if (context is null && principal is not null)
        {
            context = new DefaultHttpContext { User = principal };
        }

        return new CurrentUserService(new StubAccessor(context), db, _time, NullLogger<CurrentUserService>.Instance);
    }

    private async Task<Guid> ResolveAsync(ClaimsPrincipal? principal)
    {
        await using var db = database.NewContext();
        return await ServiceFor(db, principal).GetUserIdAsync(CancellationToken.None);
    }

    private async Task<List<User>> UsersWithAsync(string externalUserId)
    {
        await using var db = database.NewContext();
        return await db.Users.AsNoTracking().Where(user => user.ExternalUserId == externalUserId).ToListAsync();
    }

    private async Task<User> AddUserAsync(Action<User>? change = null)
    {
        var user = new User { ExternalUserId = NewExternalId(), DisplayName = "Existing person" };
        change?.Invoke(user);

        await using var db = database.NewContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<long> UserCountAsync()
    {
        await using var db = database.NewContext();
        return await db.Users.LongCountAsync();
    }

    // ---------- Existing and new users ----------

    [Fact]
    public async Task An_existing_user_is_resolved_and_left_untouched()
    {
        var existing = await AddUserAsync(user => user.DisplayName = "Maria Popescu");

        var id = await ResolveAsync(PrincipalWithOid(existing.ExternalUserId, new Claim("name", "A different name")));

        Assert.Equal(existing.Id, id);
        var row = Assert.Single(await UsersWithAsync(existing.ExternalUserId));
        Assert.Equal("Maria Popescu", row.DisplayName); // the profile belongs to the user, not to the token
    }

    [Fact]
    public async Task A_first_time_identity_gets_a_local_profile_built_from_its_claims()
    {
        var oid = NewExternalId();

        var id = await ResolveAsync(PrincipalWithOid(
            oid, new Claim("name", "Ioana Dumitru"), new Claim("email", "ioana@example.com")));

        var row = Assert.Single(await UsersWithAsync(oid));
        Assert.Equal(id, row.Id);
        Assert.Equal("Ioana Dumitru", row.DisplayName);
        Assert.Equal("ioana@example.com", row.Email);
        Assert.Null(row.DeletedAt);
        Assert.True(row.NotifyPossibleMatches && row.NotifyReportUpdates && row.NotifyActivity);
        Assert.Equal(_time.Now, row.CreatedAt);
    }

    [Fact]
    public async Task The_same_identity_always_resolves_to_the_same_user()
    {
        var oid = NewExternalId();

        var first = await ResolveAsync(PrincipalWithOid(oid));
        var second = await ResolveAsync(PrincipalWithOid(oid));

        Assert.Equal(first, second);
        Assert.Single(await UsersWithAsync(oid));
    }

    [Fact]
    public async Task The_user_is_looked_up_once_per_request()
    {
        var oid = NewExternalId();
        await using var db = database.NewContext();
        var service = ServiceFor(db, PrincipalWithOid(oid));

        var first = await service.GetUserIdAsync(CancellationToken.None);

        // Prove the second call doesn't go back to the database: the row is gone, the answer is still the same.
        await using (var other = database.NewContext())
        {
            await other.Users.Where(user => user.ExternalUserId == oid).ExecuteDeleteAsync();
        }

        Assert.Equal(first, await service.GetUserIdAsync(CancellationToken.None));
    }

    // ---------- Which claim is the identity ----------

    [Fact]
    public async Task The_oid_claim_wins_over_the_sub_claim()
    {
        var oid = NewExternalId();
        var sub = NewExternalId();

        await ResolveAsync(Principal(new Claim("sub", sub), new Claim("oid", oid)));

        Assert.Single(await UsersWithAsync(oid));
        Assert.Empty(await UsersWithAsync(sub));
    }

    [Fact]
    public async Task The_sub_claim_is_used_when_there_is_no_oid()
    {
        var sub = NewExternalId();

        var id = await ResolveAsync(Principal(new Claim("sub", sub)));

        Assert.Equal(id, Assert.Single(await UsersWithAsync(sub)).Id);
    }

    [Fact]
    public async Task Claims_renamed_by_the_ASP_NET_inbound_mapping_are_understood()
    {
        var oid = NewExternalId();
        var sub = NewExternalId();

        var viaMappedOid = await ResolveAsync(Principal(
            new Claim("http://schemas.microsoft.com/identity/claims/objectidentifier", oid)));
        var viaNameIdentifier = await ResolveAsync(Principal(new Claim(ClaimTypes.NameIdentifier, sub)));

        Assert.Equal(viaMappedOid, Assert.Single(await UsersWithAsync(oid)).Id);
        Assert.Equal(viaNameIdentifier, Assert.Single(await UsersWithAsync(sub)).Id);
    }

    [Fact]
    public async Task The_same_value_in_two_claims_is_not_ambiguous()
    {
        var oid = NewExternalId();

        await ResolveAsync(Principal(new Claim("oid", oid), new Claim("oid", oid)));

        Assert.Single(await UsersWithAsync(oid));
    }

    // ---------- Display name and email of a new profile ----------

    [Theory]
    [InlineData("given_name", "Andrei", "family_name", "Ionescu", "Andrei Ionescu")]
    [InlineData("email", "vlad.stan@example.com", "x", "y", "vlad.stan")]
    [InlineData("x", "y", "z", "w", "Reunio user")]
    [InlineData("name", "A", "x", "y", "Reunio user")] // shorter than the 2 characters the model requires
    [InlineData("name", "  Ana \t  Maria\n ", "x", "y", "Ana Maria")]
    public async Task The_display_name_falls_back_sensibly(
        string type1, string value1, string type2, string value2, string expected)
    {
        var oid = NewExternalId();

        await ResolveAsync(PrincipalWithOid(oid, new Claim(type1, value1), new Claim(type2, value2)));

        Assert.Equal(expected, Assert.Single(await UsersWithAsync(oid)).DisplayName);
    }

    [Fact]
    public async Task An_oversized_name_and_an_unusable_email_are_cut_or_dropped_never_rejected()
    {
        var oid = NewExternalId();

        await ResolveAsync(PrincipalWithOid(
            oid, new Claim("name", new string('n', 500)), new Claim("email", "not-an-email")));

        var row = Assert.Single(await UsersWithAsync(oid));
        Assert.Equal(100, row.DisplayName.Length);
        Assert.Null(row.Email);
    }

    // ---------- Missing or invalid identity ----------

    [Fact]
    public async Task A_request_without_an_http_context_is_unauthorized()
    {
        await using var db = database.NewContext();
        var service = new CurrentUserService(
            new StubAccessor(null), db, _time, NullLogger<CurrentUserService>.Instance);

        await Assert.ThrowsAsync<UnauthorizedException>(() => service.GetUserIdAsync(CancellationToken.None));
    }

    [Fact]
    public async Task An_anonymous_principal_is_unauthorized_even_when_it_carries_an_id_claim()
    {
        // No authentication type = not authenticated: the claim is just data somebody attached.
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", NewExternalId())]));
        var before = await UserCountAsync();

        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(anonymous));
        Assert.Equal(before, await UserCountAsync());
    }

    [Fact]
    public async Task A_token_without_oid_and_sub_is_unauthorized_and_creates_nothing()
    {
        var before = await UserCountAsync();

        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(Principal(
            new Claim("name", "No Subject"), new Claim("email", "nosubject@example.com"))));

        Assert.Equal(before, await UserCountAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("new\nline")]
    [InlineData("semi;colon")]
    [InlineData("deleted:0123456789abcdef0123456789abcdef")] // the placeholder User.Anonymize leaves behind
    [InlineData("../etc/passwd\\x")]
    public async Task An_invalid_identifier_is_unauthorized_and_creates_nothing(string identifier)
    {
        var before = await UserCountAsync();

        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(PrincipalWithOid(identifier)));
        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(Principal(new Claim("sub", identifier))));

        Assert.Equal(before, await UserCountAsync());
    }

    [Fact]
    public async Task An_identifier_longer_than_the_column_is_unauthorized()
    {
        var before = await UserCountAsync();

        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(PrincipalWithOid(new string('a', 129))));
        Assert.Equal(before, await UserCountAsync());

        await ResolveAsync(PrincipalWithOid(new string('b', 128))); // exactly the limit is fine
        Assert.Equal(before + 1, await UserCountAsync());
    }

    [Fact]
    public async Task Two_different_oid_values_are_ambiguous_and_unauthorized_even_with_a_valid_sub()
    {
        var before = await UserCountAsync();

        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(Principal(
            new Claim("oid", NewExternalId()), new Claim("oid", NewExternalId()), new Claim("sub", NewExternalId()))));

        Assert.Equal(before, await UserCountAsync());
    }

    // ---------- The client is not a source of identity ----------

    [Fact]
    public async Task Ids_sent_by_the_client_are_never_used_as_the_identity()
    {
        var victim = await AddUserAsync();
        var oid = NewExternalId();

        var context = new DefaultHttpContext { User = PrincipalWithOid(oid) };
        context.Request.Headers["X-User-Id"] = victim.Id.ToString();
        context.Request.Headers["X-External-User-Id"] = victim.ExternalUserId;
        context.Request.QueryString = new QueryString($"?userId={victim.Id}&oid={victim.ExternalUserId}");

        await using var db = database.NewContext();
        var id = await ServiceFor(db, null, context).GetUserIdAsync(CancellationToken.None);

        Assert.NotEqual(victim.Id, id);
        Assert.Equal(id, Assert.Single(await UsersWithAsync(oid)).Id);
    }

    // ---------- Deleted (anonymized) accounts ----------

    [Fact]
    public async Task A_deleted_account_that_still_carries_its_external_id_is_forbidden()
    {
        // Not reachable through Anonymize (it replaces the id), but the guard must hold for inconsistent data.
        var deleted = await AddUserAsync(user => user.DeletedAt = _time.Now);

        await Assert.ThrowsAsync<ForbiddenException>(
            () => ResolveAsync(PrincipalWithOid(deleted.ExternalUserId)));
    }

    [Fact]
    public async Task A_properly_anonymized_account_cannot_be_reached_through_its_placeholder_id()
    {
        var user = await AddUserAsync();
        var original = user.ExternalUserId;
        var placeholder = await AnonymizeAsync(user.Id);

        Assert.StartsWith("deleted:", placeholder);
        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(PrincipalWithOid(placeholder)));
        await Assert.ThrowsAsync<UnauthorizedException>(() => ResolveAsync(Principal(new Claim("sub", placeholder))));
        Assert.Empty(await UsersWithAsync(original));
    }

    [Fact]
    public async Task A_person_who_deleted_the_account_and_signs_in_again_gets_a_new_empty_profile()
    {
        // User.Anonymize releases the external id on purpose ("the same person signing in again gets a new profile").
        var user = await AddUserAsync();
        var original = user.ExternalUserId;
        await AnonymizeAsync(user.Id);

        var newId = await ResolveAsync(PrincipalWithOid(original));

        Assert.NotEqual(user.Id, newId);
        Assert.Equal(newId, Assert.Single(await UsersWithAsync(original)).Id);
    }

    private async Task<string> AnonymizeAsync(Guid userId)
    {
        await using var db = database.NewContext();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.Anonymize(_time.Now);
        await db.SaveChangesAsync();
        return user.ExternalUserId;
    }

    // ---------- Concurrent first requests ----------

    [Fact]
    public async Task Many_simultaneous_first_requests_create_exactly_one_user()
    {
        var oid = NewExternalId();
        using var start = new ManualResetEventSlim(false);

        var requests = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            await using var db = database.NewContext(); // each request has its own context, like in the API
            var service = ServiceFor(db, PrincipalWithOid(oid));
            start.Wait();
            return await service.GetUserIdAsync(CancellationToken.None);
        })).ToList();

        start.Set();
        var ids = await Task.WhenAll(requests);

        Assert.Single(ids.Distinct());
        Assert.Equal(ids[0], Assert.Single(await UsersWithAsync(oid)).Id);
    }

    [Fact]
    public async Task Losing_the_race_to_a_concurrent_insert_returns_the_winners_row()
    {
        // Deterministic version of the race: right before OUR insert, another request commits the same identity.
        var oid = NewExternalId();
        var winnerId = Guid.NewGuid();
        var interceptor = new InsertCompetingUserInterceptor(database, oid, winnerId);

        await using var db = database.NewContext(interceptor);
        var id = await ServiceFor(db, PrincipalWithOid(oid)).GetUserIdAsync(CancellationToken.None);

        Assert.True(interceptor.Fired);
        Assert.Equal(winnerId, id);
        Assert.Equal(winnerId, Assert.Single(await UsersWithAsync(oid)).Id);
        Assert.Empty(db.ChangeTracker.Entries()); // the losing insert was forgotten
    }

    [Fact]
    public async Task Losing_the_race_to_an_account_that_was_deleted_meanwhile_is_forbidden()
    {
        var oid = NewExternalId();
        var interceptor = new InsertCompetingUserInterceptor(database, oid, Guid.NewGuid(), deletedAt: _time.Now);

        await using var db = database.NewContext(interceptor);

        await Assert.ThrowsAsync<ForbiddenException>(
            () => ServiceFor(db, PrincipalWithOid(oid)).GetUserIdAsync(CancellationToken.None));
    }

    private sealed class InsertCompetingUserInterceptor(
        DatabaseFixture database, string externalUserId, Guid winnerId, DateTimeOffset? deletedAt = null)
        : SaveChangesInterceptor
    {
        public bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Fired)
            {
                Fired = true;

                await using var other = database.NewContext();
                other.Users.Add(new User
                {
                    Id = winnerId,
                    ExternalUserId = externalUserId,
                    DisplayName = "Winner",
                    DeletedAt = deletedAt,
                });
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }
}
