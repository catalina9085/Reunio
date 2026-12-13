using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Reunio.Api.Common;

public static class DbUpdateExceptionExtensions
{
    /// <summary>True when SQL Server rejected the write because of a PRIMARY KEY (2627) or unique index (2601) violation.</summary>
    public static bool IsUniqueConstraintViolation(this DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
