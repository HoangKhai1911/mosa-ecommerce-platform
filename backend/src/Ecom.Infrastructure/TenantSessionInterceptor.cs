using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ecom.Infrastructure;

/// <summary>
/// Writes the tenant scope into SESSION_CONTEXT on EVERY connection open, including a NULL/'off' value when the
/// scope is empty. Overwriting on every open means a pooled connection can never carry a previous request's tenant,
/// even if the driver did not reset the session. The values are NOT read-only because the next open must overwrite them.
/// </summary>
public sealed class TenantSessionInterceptor : DbConnectionInterceptor
{
    private const string Sql =
        "EXEC sys.sp_set_session_context @key = N'tenant_id', @value = @t, @read_only = 0;" +
        "EXEC sys.sp_set_session_context @key = N'bypass_rls', @value = @b, @read_only = 0;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = Build(connection, eventData);
        cmd.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var cmd = Build(connection, eventData);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbCommand Build(DbConnection connection, ConnectionEndEventData eventData)
    {
        var scope = (eventData.Context as EcomDbContext)?.Scope ?? TenantScope.None;
        var cmd = connection.CreateCommand();
        cmd.CommandText = Sql;
        cmd.Parameters.Add(new SqlParameter("@t", SqlDbType.NVarChar, 36)
        {
            Value = scope.TenantId?.ToString() ?? (object)DBNull.Value,
        });
        cmd.Parameters.Add(new SqlParameter("@b", SqlDbType.NVarChar, 3) { Value = scope.Bypass ? "on" : "off" });
        return cmd;
    }
}
