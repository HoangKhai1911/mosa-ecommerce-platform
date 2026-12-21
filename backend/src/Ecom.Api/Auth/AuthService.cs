using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Auth;

public sealed class AuthService
{
    private static readonly HashSet<string> ReservedSlugs = new()
    {
        "www", "api", "admin", "app", "dashboard", "support", "mail", "static", "cdn", "billing", "status",
    };

    private readonly ITenantDb _db;
    private readonly IPasswordService _passwords;
    private readonly SessionsService _sessions;

    public AuthService(ITenantDb db, IPasswordService passwords, SessionsService sessions)
    {
        _db = db;
        _passwords = passwords;
        _sessions = sessions;
    }

    /// <summary>Registers a store whose owner's email was already verified by an emailed link: the store opens at once.</summary>
    public Task<object> RegisterVerifiedTenantAsync(RegisterTenantRequest dto, CancellationToken ct = default) =>
        RegisterCoreAsync(dto, activate: true, emailVerified: true, ct);

    private async Task<object> RegisterCoreAsync(RegisterTenantRequest dto, bool activate, bool emailVerified, CancellationToken ct)
    {
        if (ReservedSlugs.Contains(dto.Slug)) throw new AppException(400, "Slug is not available");
        var passwordHash = _passwords.Hash(dto.Password);

        try
        {
            return await _db.InSystemAsync<object>(async ctx =>
            {
                var user = new User
                {
                    Email = dto.Email.ToLowerInvariant(),
                    Phone = dto.Phone,
                    PasswordHash = passwordHash,
                    UserType = UserType.TenantUser,
                    EmailVerifiedAt = emailVerified ? DateTime.UtcNow : null,
                };
                var tenant = new Tenant { Slug = dto.Slug, Name = dto.BrandName ?? dto.LegalName, Status = activate ? TenantStatus.Active : TenantStatus.Draft };
                var profile = new CompanyProfile
                {
                    TenantId = tenant.Id,
                    BusinessType = dto.BusinessType,
                    LegalName = dto.LegalName,
                    BrandName = dto.BrandName,
                    TaxCode = dto.TaxCode,
                };
                var ownerRole = new Role { TenantId = tenant.Id, Name = "Owner", IsSystem = true };

                ctx.Users.Add(user);
                ctx.Tenants.Add(tenant);
                ctx.CompanyProfiles.Add(profile);
                ctx.Roles.Add(ownerRole);
                ctx.RolePermissions.AddRange(Permissions.Tenant.Select(code =>
                    new RolePermission { RoleId = ownerRole.Id, TenantId = tenant.Id, PermissionCode = code }));
                ctx.Memberships.Add(new Membership { UserId = user.Id, TenantId = tenant.Id, RoleId = ownerRole.Id });
                // Ready-made staff roles: the owner only has to pick one when adding a person.
                foreach (var template in RoleTemplates.All)
                {
                    var templateRole = new Role { TenantId = tenant.Id, Name = template.Name };
                    ctx.Roles.Add(templateRole);
                    ctx.RolePermissions.AddRange(template.Permissions.Select(code =>
                        new RolePermission { RoleId = templateRole.Id, TenantId = tenant.Id, PermissionCode = code }));
                }
                ctx.AuditLogs.Add(AuditLog.Create(tenant.Id, user.Id, "tenant.registered", new { slug = tenant.Slug, activated = activate }));

                await Ecom.Api.Billing.BillingService.StartTrialAsync(ctx, tenant, ct);
                return new { userId = user.Id, tenantId = tenant.Id, status = tenant.Status.ToString() };
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            // Generic message so attackers cannot probe which email, tax code or slug already exists.
            throw new AppException(409, "These registration details are already in use");
        }
    }

    public async Task<LoginResult> LoginAsync(LoginRequest dto, CancellationToken ct = default)
    {
        var email = dto.Email.ToLowerInvariant();
        var user = await _db.UnscopedAsync(ctx => ctx.Users.FirstOrDefaultAsync(u => u.Email == email, ct), ct);

        // Verify even for unknown emails (against a dummy hash) so response time does not reveal account existence.
        if (!_passwords.Verify(user?.PasswordHash, dto.Password) || user is null)
            throw new AppException(401, "Invalid email or password");

        // Each sign-in page serves one kind of account. A mismatch gets the same answer as a wrong password.
        if (dto.Portal == "platform" && user.UserType != UserType.PlatformAdmin) throw new AppException(401, "Invalid email or password");
        if (dto.Portal is "business" or "staff" && user.UserType != UserType.TenantUser) throw new AppException(401, "Invalid email or password");

        if (user.UserType == UserType.PlatformAdmin)
        {
            var admin = await _sessions.StartAsync(user.Id, user.UserType, null, ct);
            return new LoginResult(admin.AccessToken, admin.RefreshToken, false, null, null);
        }

        var tenants = await _db.InSystemAsync(ctx =>
            ctx.Memberships
                .Where(m => m.UserId == user.Id && m.Status == MembershipStatus.Active)
                .Where(m => dto.Portal == null || (dto.Portal == "business" ? m.Role.IsSystem : !m.Role.IsSystem))
                .Select(m => new TenantSummary(m.Tenant.Id, m.Tenant.Slug, m.Tenant.Name, m.Tenant.Status))
                .ToListAsync(ct), ct);

        if (tenants.Count == 0)
            throw new AppException(401, dto.Portal == null ? "This account does not belong to any store" : "Invalid email or password");

        TenantSummary? chosen;
        if (dto.TenantId is { } wanted)
        {
            chosen = tenants.FirstOrDefault(t => t.Id == wanted)
                     ?? throw new AppException(401, "You do not have access to this store");
        }
        else if (tenants.Count == 1)
        {
            chosen = tenants[0];
        }
        else
        {
            return new LoginResult(null, null, true, null, tenants);
        }

        var pair = await _sessions.StartAsync(user.Id, user.UserType, chosen.Id, ct, user.MustChangePassword);
        // The owner sees "last signed in" per team member; the entry also tells which sign-in page was used.
        await _db.InTenantAsync(chosen.Id, ctx =>
        {
            ctx.AuditLogs.Add(AuditLog.Create(chosen.Id, user.Id, "auth.login", new { portal = dto.Portal ?? "any" }));
            return Task.FromResult(true);
        }, ct);
        return new LoginResult(pair.AccessToken, pair.RefreshToken, false, chosen, null, user.MustChangePassword);
    }
}
