using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Reunio.Api.Data;

/// <summary>
/// Lets `dotnet ef migrations add` work without a configured connection string.
/// Only used by the EF tooling; the app itself reads ConnectionStrings:ReunioDb.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ReunioDbContext>
{
    public ReunioDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ReunioDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=Reunio;Trusted_Connection=True;")
            .Options;

        return new ReunioDbContext(options);
    }
}
