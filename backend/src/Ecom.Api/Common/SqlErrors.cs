using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Common;

public static class SqlErrors
{
    /// <summary>2601 / 2627 = duplicate key / unique constraint violation.</summary>
    public static bool IsUniqueViolation(DbUpdateException e) =>
        e.InnerException is SqlException { Number: 2601 or 2627 };
}
