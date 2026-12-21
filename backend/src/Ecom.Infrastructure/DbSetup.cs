using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ecom.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Infrastructure;

/// <summary>
/// One-shot environment setup, run with the OWNER connection string:
/// create database and (optional) app login, create/migrate schema, apply Row-Level Security, seed reference data.
/// Idempotent. The app login is optional. Triggered by `dotnet run --project src/Ecom.Api -- setup`.
/// </summary>
public static class DbSetup
{
    private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);

    public static async Task RunAsync(
        string ownerConnectionString, string? appConnectionString,
        string adminEmail, string adminPassword,
        Func<string, string> hashPassword, Action<string> log)
    {
        var owner = new SqlConnectionStringBuilder(ownerConnectionString);
        var db = owner.InitialCatalog;
        if (!Identifier.IsMatch(db)) throw new InvalidOperationException("DefaultConnection needs a simple Database name.");
        if (string.IsNullOrWhiteSpace(adminEmail) || adminPassword.Length < 12)
            throw new InvalidOperationException("Seed:AdminEmail and Seed:AdminPassword (>= 12 chars) are required.");

        string? appUser = null, appPassword = null;
        if (!string.IsNullOrWhiteSpace(appConnectionString))
        {
            var app = new SqlConnectionStringBuilder(appConnectionString);
            if (app.IntegratedSecurity) throw new InvalidOperationException("ConnectionStrings:App must be a SQL login (User Id/Password), not Windows authentication.");
            appUser = app.UserID; appPassword = app.Password;
            if (!Identifier.IsMatch(appUser)) throw new InvalidOperationException("App connection string needs a simple User Id.");
            if (string.IsNullOrEmpty(appPassword)) throw new InvalidOperationException("App connection string needs a Password.");
            if (!string.Equals(app.InitialCatalog, db, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("ConnectionStrings:App and DefaultConnection must use the same Database.");
        }

        var master = new SqlConnectionStringBuilder(ownerConnectionString) { InitialCatalog = "master" }.ConnectionString;

        log($"Ensuring database [{db}]");
        await ExecAsync(master, $"IF DB_ID(N'{db}') IS NULL CREATE DATABASE [{db}];");
        if (appUser != null)
        {
            var pw = appPassword!.Replace("'", "''");
            await ExecAsync(master,
                $"IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'{appUser}') " +
                $"CREATE LOGIN [{appUser}] WITH PASSWORD = N'{pw}', CHECK_POLICY = OFF;");
        }

        var options = new DbContextOptionsBuilder<EcomDbContext>()
            .UseSqlServer(ownerConnectionString)
            .AddInterceptors(new TenantSessionInterceptor())
            .Options;
        await using var ctx = new EcomDbContext(options) { Scope = TenantScope.System };

        if (ctx.Database.GetMigrations().Any())
        {
            log("Applying EF Core migrations");
            await ctx.Database.MigrateAsync();
        }
        else
        {
            // Safety guard: never create tables inside a database that holds someone else's data,
            // and never pretend a half-old schema is current (EnsureCreated cannot add tables later).
            var existing = (await QueryNamesAsync(ownerConnectionString, "SELECT name FROM sys.tables")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var expected = ctx.Model.GetEntityTypes().Select(e => e.GetTableName()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (existing.Count > 0 && !existing.Contains("tenants"))
                throw new InvalidOperationException(
                    $"Database [{db}] already contains {existing.Count} table(s) that do not belong to this project " +
                    $"(e.g. {string.Join(", ", existing.Take(3))}). Setup stopped and changed nothing. " +
                    "Point DefaultConnection at an empty or new database name.");
            var missing = expected.Where(t => !existing.Contains(t)).ToList();
            if (existing.Count > 0 && missing.Count > 0)
                throw new InvalidOperationException(
                    $"Database [{db}] has an older schema (missing: {string.Join(", ", missing.Take(5))}...). " +
                    "EnsureCreated cannot upgrade it. Drop the development database or use a new name, " +
                    "or generate EF migrations (dotnet ef migrations add ...) and re-run setup.");
            if (existing.Count == 0)
            {
                log("No migrations found: creating schema with EnsureCreated (development only)");
                await ctx.Database.EnsureCreatedAsync();
            }
            else log("Schema already present");
        }

        log("Applying Row-Level Security");
        await RunScriptAsync(ownerConnectionString, ReadEmbedded("rls-core.sql"));
        if (appUser != null)
        {
            log($"Applying least-privilege grants for [{appUser}]");
            await RunScriptAsync(ownerConnectionString, ReadEmbedded("app-user.sql").Replace("{{APP_USER}}", appUser));
        }
        else
            log("WARNING: no ConnectionStrings:App configured. The API will run with the owner login, which bypasses Row-Level Security " +
                "and the append-only audit DENY. Fine for local development only.");

        log("Seeding reference data");
        await SeedAsync(ctx, adminEmail.ToLowerInvariant(), adminPassword, hashPassword);
        log("Setup complete");
    }

    private static async Task RunScriptAsync(string connectionString, string script)
    {
        foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch))
                await ExecAsync(connectionString, batch);
    }

    private static async Task<List<string>> QueryNamesAsync(string connectionString, string sql)
    {
        var result = new List<string>();
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result.Add(r.GetString(0));
        return result;
    }

    private static async Task SeedAsync(EcomDbContext ctx, string adminEmail, string adminPassword, Func<string, string> hash)
    {
        var existing = (await ctx.Permissions.Select(p => p.Code).ToListAsync()).ToHashSet();
        foreach (var code in Permissions.Tenant.Concat(Permissions.Platform).Where(c => !existing.Contains(c)))
            ctx.Permissions.Add(new Permission { Code = code });

        if (!await ctx.Plans.AnyAsync(p => p.Code == "trial"))
            ctx.Plans.Add(new Plan
            {
                Code = "trial", Name = "Trial", PriceVnd = 0,
                Quotas = JsonSerializer.Serialize(new { products = 50, staff = 3, aiTokensPerMonth = 100000, loyaltyTiers = 0 }),
            });
        if (!await ctx.Plans.AnyAsync(p => p.Code == "pro"))
            ctx.Plans.Add(new Plan
            {
                Code = "pro", Name = "Pro", PriceVnd = 499000,
                Quotas = JsonSerializer.Serialize(new { products = 5000, staff = 20, aiTokensPerMonth = 3000000, loyaltyTiers = 4 }),
            });

        if (!await ctx.Users.AnyAsync(u => u.Email == adminEmail))
            ctx.Users.Add(new User { Email = adminEmail, PasswordHash = hash(adminPassword), UserType = UserType.PlatformAdmin });

        await ctx.SaveChangesAsync();
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        await cmd.ExecuteNonQueryAsync();
    }

    private static string ReadEmbedded(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase));
        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
