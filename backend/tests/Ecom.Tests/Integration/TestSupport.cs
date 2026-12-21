using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>Integration tests run only when ECOM_TEST_APP_CS (a connection string; a least-privilege SQL login is best) is set.</summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute()
    {
        if (string.IsNullOrEmpty(TestSupport.ConnectionString))
            Skip = "Set ECOM_TEST_APP_CS to the app_user connection string and run " +
                   "`dotnet run --project src/Ecom.Api -- setup` first.";
    }
}

/// <summary>
/// For tests that rely on permissions (DENY): sysadmin/owner logins ignore them, so these only run with a SQL login
/// that was set up by `setup` with ConnectionStrings:App (least privilege), i.e. not with Windows authentication.
/// </summary>
public sealed class LeastPrivilegeFactAttribute : FactAttribute
{
    public LeastPrivilegeFactAttribute()
    {
        var cs = TestSupport.ConnectionString;
        if (string.IsNullOrEmpty(cs)) Skip = "Set ECOM_TEST_APP_CS first.";
        else if (TestSupport.IsIntegratedSecurity) Skip = "Needs the least-privilege SQL login (ConnectionStrings:App); Windows auth is usually sysadmin and ignores DENY.";
    }
}

public static class TestSupport
{
    public static bool IsIntegratedSecurity =>
        !string.IsNullOrEmpty(ConnectionString) && new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(ConnectionString).IntegratedSecurity;

    public static string? ConnectionString => Environment.GetEnvironmentVariable("ECOM_TEST_APP_CS");

    /// <summary>Same wiring as production: app_user connection plus the tenant-scope interceptor.</summary>
    public static ITenantDb CreateDb()
    {
        var options = new DbContextOptionsBuilder<EcomDbContext>()
            .UseSqlServer(ConnectionString ?? "Server=unused")
            .AddInterceptors(new TenantSessionInterceptor())
            .Options;
        return new TenantDb(new LambdaFactory(() => new EcomDbContext(options)));
    }

    private sealed class LambdaFactory : IDbContextFactory<EcomDbContext>
    {
        private readonly Func<EcomDbContext> _create;
        public LambdaFactory(Func<EcomDbContext> create) => _create = create;
        public EcomDbContext CreateDbContext() => _create();
    }
}
