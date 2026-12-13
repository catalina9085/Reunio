using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;

namespace Reunio.Api.Data.Seeding;

/// <summary>
/// Loads the development sample data into the database. It runs ONLY in the Development environment (Program.cs
/// calls <see cref="SeedAsync"/> once at startup, after the container is built) and never touches the schema:
/// the tables must already exist (<c>dotnet ef database update</c>). It also refuses to write into a database that is
/// not on this machine (see <see cref="IsLocalDatabase"/>), e.g. when user secrets point Development at Azure SQL.
///
/// Idempotent: every seed row has a fixed id, and only the rows whose id is missing are inserted. Running it again
/// adds nothing, and rows edited or deleted-and-recreated by hand are not overwritten. Two instances starting at
/// the same moment are safe too: the loser hits the primary key and simply stops.
/// </summary>
public static class DevelopmentDataSeeder
{
    /// <summary>Seeds everything and returns the number of rows inserted. Does nothing outside Development.</summary>
    public static async Task<int> SeedAsync(
        IServiceProvider services, IHostEnvironment environment, ILogger logger, CancellationToken cancellationToken = default)
    {
        if (!environment.IsDevelopment())
        {
            return 0;
        }

        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReunioDbContext>();

            // Development configuration can be overridden (user secrets, environment variables): never write sample
            // data into a database that is not on this machine.
            var connectionString = db.Database.GetConnectionString();
            if (!IsLocalDatabase(connectionString))
            {
                logger.LogWarning(
                    "Development data was NOT seeded: the configured database server '{Server}' is not on this machine. " +
                    "Point ConnectionStrings:ReunioDb at LocalDB to get the sample organizations.",
                    ServerOf(connectionString));
                return 0;
            }

            var inserted = await SeedOrganizationsAsync(db, cancellationToken);
            logger.LogInformation(
                inserted > 0
                    ? "Development data: {Count} sample organization(s) added."
                    : "Development data: the sample organizations are already there.",
                inserted);
            return inserted;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Typically: LocalDB is not running, or the migrations are not applied. The API itself can still start.
            logger.LogWarning(
                exception,
                "Development data was not seeded. Make sure LocalDB is running and the database is up to date " +
                "(dotnet ef database update --project backend), then restart the API.");
            return 0;
        }
    }

    /// <summary>
    /// True when the connection string points at SQL Server on this machine: LocalDB, "(local)", ".", localhost,
    /// a loopback address or this computer's name (with any protocol prefix, instance or port). Anything else,
    /// e.g. an Azure SQL server, and anything that cannot be parsed, is not local.
    /// </summary>
    public static bool IsLocalDatabase(string? connectionString)
    {
        var server = ServerOf(connectionString);
        if (server is null)
        {
            return false;
        }

        return server.Equals("(localdb)", StringComparison.OrdinalIgnoreCase)
               || server.Equals("(local)", StringComparison.OrdinalIgnoreCase)
               || server is "." or "127.0.0.1" or "::1" or "[::1]"
               || server.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || server.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The host part of the data source ("tcp:server\instance,1433" gives "server"); null when there is none.</summary>
    private static string? ServerOf(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        string dataSource;
        try
        {
            dataSource = new SqlConnectionStringBuilder(connectionString).DataSource.Trim();
        }
        catch (ArgumentException)
        {
            return null;
        }

        var colon = dataSource.IndexOf(':');
        if (colon > 0 && dataSource[..colon] is "tcp" or "np" or "lpc" or "admin")
        {
            dataSource = dataSource[(colon + 1)..];
        }

        var end = dataSource.IndexOfAny(['\\', ',']);
        var host = (end >= 0 ? dataSource[..end] : dataSource).Trim();
        return host.Length == 0 ? null : host;
    }

    /// <summary>Inserts the sample organizations that are not in the database yet. Returns how many were inserted.</summary>
    public static async Task<int> SeedOrganizationsAsync(ReunioDbContext db, CancellationToken cancellationToken)
    {
        var seed = OrganizationSeedData.Create();
        var ids = seed.Select(organization => organization.Id).ToList();

        var existing = (await db.Organizations
                .AsNoTracking()
                .Where(organization => ids.Contains(organization.Id))
                .Select(organization => organization.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var missing = seed.Where(organization => !existing.Contains(organization.Id)).ToList();
        if (missing.Count == 0)
        {
            return 0;
        }

        db.Organizations.AddRange(missing);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueConstraintViolation())
        {
            // Another instance seeded the same rows between our read and our insert (one transaction: all or nothing).
            db.ChangeTracker.Clear();
            return 0;
        }

        return missing.Count;
    }
}
