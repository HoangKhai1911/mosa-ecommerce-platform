using Ecom.Api.Auth;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Roles;

public sealed class RolesService
{
    private readonly ITenantDb _db;
    private readonly IPermissionService _perms;

    public RolesService(ITenantDb db, IPermissionService perms)
    {
        _db = db;
        _perms = perms;
    }

    public IReadOnlyList<string> Catalog() => Permissions.Tenant;

    public Task<object> ListAsync(Guid tenantId, CancellationToken ct = default) =>
        _db.InTenantAsync<object>(tenantId, async ctx =>
        {
            var roles = await ctx.Roles.OrderBy(r => r.Name).Select(r => new
            {
                r.Id, r.Name, r.IsSystem,
                Members = r.Memberships.Count,
                Permissions = r.Permissions.Select(p => p.PermissionCode).OrderBy(c => c).ToList(),
            }).ToListAsync(ct);
            return roles;
        }, ct);

    public async Task<object> CreateAsync(Guid tenantId, Guid actorId, CreateRoleRequest dto, CancellationToken ct = default)
    {
        AssertKnown(dto.Permissions);
        var actorPerms = await _perms.ForMemberAsync(actorId, tenantId, ct);
        AssertNoEscalation(actorPerms, Array.Empty<string>(), dto.Permissions);

        try
        {
            return await _db.InTenantAsync<object>(tenantId, ctx =>
            {
                var role = new Role { TenantId = tenantId, Name = dto.Name.Trim() };
                ctx.Roles.Add(role);
                ctx.RolePermissions.AddRange(dto.Permissions.Distinct().Select(code =>
                    new RolePermission { RoleId = role.Id, TenantId = tenantId, PermissionCode = code }));
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorId, "role.created",
                    new { roleId = role.Id, permissions = dto.Permissions }));
                return Task.FromResult<object>(new { id = role.Id, name = role.Name });
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            throw new AppException(409, "A role with this name already exists");
        }
    }

    public async Task<object> UpdateAsync(Guid tenantId, Guid actorId, Guid roleId, UpdateRoleRequest dto, CancellationToken ct = default)
    {
        if (dto.Permissions is not null) AssertKnown(dto.Permissions);
        var actorPerms = await _perms.ForMemberAsync(actorId, tenantId, ct);

        try
        {
            return await _db.InTenantAsync<object>(tenantId, async ctx =>
            {
                var role = await ctx.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == roleId, ct)
                           ?? throw new AppException(404, "Role not found");
                if (role.IsSystem) throw new AppException(403, "System roles cannot be modified");

                if (dto.Permissions is not null)
                {
                    var current = role.Permissions.Select(p => p.PermissionCode).ToList();
                    AssertNoEscalation(actorPerms, current, dto.Permissions);

                    // Apply a diff (not delete-all/re-add) so unchanged rows are never touched.
                    var next = dto.Permissions.Distinct().ToHashSet();
                    foreach (var rp in role.Permissions.Where(p => !next.Contains(p.PermissionCode)).ToList())
                        ctx.RolePermissions.Remove(rp);
                    foreach (var code in next.Except(current))
                        ctx.RolePermissions.Add(new RolePermission { RoleId = roleId, TenantId = tenantId, PermissionCode = code });
                }
                if (dto.Name is not null) role.Name = dto.Name.Trim();

                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorId, "role.updated",
                    new { roleId, name = dto.Name, permissions = dto.Permissions }));
                return new { id = roleId };
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            throw new AppException(409, "A role with this name already exists");
        }
    }

    public Task<object> RemoveAsync(Guid tenantId, Guid actorId, Guid roleId, CancellationToken ct = default) =>
        _db.InTenantAsync<object>(tenantId, async ctx =>
        {
            var role = await ctx.Roles.FirstOrDefaultAsync(r => r.Id == roleId, ct)
                       ?? throw new AppException(404, "Role not found");
            if (role.IsSystem) throw new AppException(403, "System roles cannot be deleted");

            var members = await ctx.Memberships.CountAsync(m => m.RoleId == roleId, ct);
            var invites = await ctx.Invitations.CountAsync(i => i.RoleId == roleId && i.AcceptedAt == null && i.RevokedAt == null, ct);
            if (members + invites > 0) throw new AppException(409, "Role is still assigned to members or pending invitations");

            ctx.Roles.Remove(role);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorId, "role.deleted", new { roleId, name = role.Name }));
            return new { id = roleId };
        }, ct);

    private static void AssertKnown(IEnumerable<string> requested)
    {
        var unknown = RoleRules.UnknownPermissions(requested);
        if (unknown.Count > 0) throw new AppException(400, $"Unknown permissions: {string.Join(", ", unknown)}");
    }

    private static void AssertNoEscalation(HashSet<string> actor, IEnumerable<string> current, IEnumerable<string> next)
    {
        var denied = RoleRules.EscalatedPermissions(actor, current, next);
        if (denied.Count > 0)
            throw new AppException(403, $"You cannot grant permissions you do not hold: {string.Join(", ", denied)}");
    }
}
