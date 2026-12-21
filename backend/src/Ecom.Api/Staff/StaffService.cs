using Ecom.Api.Auth;
using Ecom.Api.Common;
using Ecom.Api.Reports;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Staff;

public sealed class StaffService
{
    /// <summary>Audit action written when someone signs in to a store.</summary>
    public const string SignInAction = "auth.login";

    private static readonly TimeSpan InviteTtl = TimeSpan.FromDays(7);
    private const string InvalidInvite = "Invitation is invalid or expired";

    private readonly ITenantDb _db;
    private readonly IPermissionService _perms;
    private readonly IMailer _mailer;
    private readonly IPasswordService _passwords;
    private readonly string _appUrl;

    public StaffService(ITenantDb db, IPermissionService perms, IMailer mailer, IPasswordService passwords, IConfiguration config)
    {
        _db = db;
        _perms = perms;
        _mailer = mailer;
        _passwords = passwords;
        _appUrl = config["App:Url"] ?? "http://localhost:3000";
    }

    /// <summary>The team with, for each person, when they last signed in, when they last did anything, and how much they did this week.</summary>
    public Task<object> ListAsync(Guid tenantId, CancellationToken ct = default) =>
        _db.InTenantAsync<object>(tenantId, async ctx =>
        {
            var members = await ctx.Memberships.AsNoTracking().OrderBy(m => m.Id).Select(m => new
            {
                MembershipId = m.Id,
                m.UserId,
                m.User.Email,
                m.User.Phone,
                Status = m.Status.ToString(),
                Role = new { m.Role.Id, m.Role.Name, m.Role.IsSystem },
            }).ToListAsync(ct);

            var ids = members.Select(m => m.UserId).ToList();
            var weekAgo = DateTime.UtcNow.AddDays(-7);
            var activity = await ctx.AuditLogs.AsNoTracking()
                .Where(a => a.ActorId != null && ids.Contains(a.ActorId.Value))
                .GroupBy(a => a.ActorId!.Value)
                .Select(g => new { UserId = g.Key, Last = g.Max(a => a.CreatedAt), Week = g.Count(a => a.CreatedAt >= weekAgo && a.Action != SignInAction) })
                .ToListAsync(ct);
            var signIns = await ctx.AuditLogs.AsNoTracking()
                .Where(a => a.Action == SignInAction && a.ActorId != null && ids.Contains(a.ActorId.Value))
                .GroupBy(a => a.ActorId!.Value)
                .Select(g => new { UserId = g.Key, Last = g.Max(a => a.CreatedAt) })
                .ToListAsync(ct);
            var lastActive = activity.ToDictionary(x => x.UserId);
            var lastSignIn = signIns.ToDictionary(x => x.UserId);

            return members.Select(m => new
            {
                m.MembershipId,
                m.UserId,
                m.Email,
                m.Phone,
                m.Status,
                m.Role,
                LastSignInAt = lastSignIn.TryGetValue(m.UserId, out var si) ? (DateTime?)si.Last : null,
                LastActiveAt = lastActive.TryGetValue(m.UserId, out var la) ? (DateTime?)la.Last : null,
                ActionsLast7Days = lastActive.TryGetValue(m.UserId, out var wk) ? wk.Week : 0,
            }).ToList();
        }, ct);

    /// <summary>Everything one team member did in this store, newest first (the audit entries they are the actor of).</summary>
    public Task<PageResult<AuditRow>> ActivityAsync(Guid tenantId, Guid membershipId, int? page, int? pageSize, CancellationToken ct = default)
    {
        var (p, size) = Paging.Normalize(page, pageSize, 100);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var member = await ctx.Memberships.AsNoTracking().Where(m => m.Id == membershipId)
                .Select(m => new { m.UserId, m.User.Email }).FirstOrDefaultAsync(ct)
                ?? throw new AppException(404, "Member not found");
            var query = ctx.AuditLogs.AsNoTracking().Where(a => a.ActorId == member.UserId);
            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(a => a.CreatedAt).Skip((p - 1) * size).Take(size)
                .Select(a => new { a.Id, a.Action, a.Detail, a.CreatedAt }).ToListAsync(ct);
            return new PageResult<AuditRow>(
                rows.Select(r => new AuditRow(r.Id, r.Action, member.Email, r.Detail, r.CreatedAt, member.UserId)).ToList(), p, size, total);
        }, ct);
    }

    public async Task<object> InviteAsync(Guid tenantId, Guid actorId, InviteStaffRequest dto, CancellationToken ct = default)
    {
        var email = dto.Email.ToLowerInvariant();
        var actorPerms = await _perms.ForMemberAsync(actorId, tenantId, ct);
        var (token, hash) = TokenUtil.Generate();

        await _db.InTenantAsync(tenantId, async ctx =>
        {
            var role = await ctx.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == dto.RoleId, ct)
                       ?? throw new AppException(400, "Role not found");
            if (role.IsSystem) throw new AppException(403, "The owner role cannot be assigned by invitation");

            if (RoleRules.EscalatedPermissions(actorPerms, Array.Empty<string>(), role.Permissions.Select(p => p.PermissionCode)).Count > 0)
                throw new AppException(403, "You cannot invite someone into a role with permissions you do not hold");

            if (await ctx.Memberships.AnyAsync(m => m.TenantId == tenantId && m.User.Email == email, ct))
                throw new AppException(409, "This person is already a member of the store");

            // Plan quota "staff": members plus invitations still waiting count toward the limit.
            var quotas = await (from t in ctx.Tenants join pl in ctx.Plans on t.PlanId equals pl.Id where t.Id == tenantId select pl.Quotas).FirstOrDefaultAsync(ct);
            if (quotas is not null)
            {
                var limit = Ecom.Api.Billing.BillingService.ParseQuotas(quotas).Staff;
                var used = await ctx.Memberships.CountAsync(m => m.TenantId == tenantId && m.Status != MembershipStatus.Disabled, ct)
                           + await ctx.Invitations.CountAsync(i => i.TenantId == tenantId && i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > DateTime.UtcNow && i.Email != email, ct);
                if (used >= limit) throw new AppException(402, $"Your plan allows {limit} staff accounts. Upgrade the plan to invite more people.");
            }

            DateTime? now = DateTime.UtcNow;
            await ctx.Invitations
                .Where(i => i.TenantId == tenantId && i.Email == email && i.AcceptedAt == null && i.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedAt, now), ct);

            ctx.Invitations.Add(new Invitation
            {
                TenantId = tenantId, Email = email, RoleId = role.Id, TokenHash = hash,
                InvitedBy = actorId, ExpiresAt = DateTime.UtcNow.Add(InviteTtl),
            });
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorId, "staff.invited", new { email, roleId = role.Id }));
            return true;
        }, ct);

        // The raw token only ever travels by email; it is never returned from the API.
        await _mailer.SendAsync(email, "You have been invited to join a store",
            $"Accept your invitation: {_appUrl}/accept-invite?token={token}\nThis link expires in 7 days.");
        return new { status = "invited" };
    }

    /// <summary>Public endpoint: possession of the emailed token proves control of the invited address.</summary>
    /// <summary>The store owner creates the account directly. The person signs in at the staff page and must choose their own password first.</summary>
    public async Task<object> CreateAsync(Guid tenantId, Guid actorId, CreateStaffRequest dto, CancellationToken ct = default)
    {
        var email = dto.Email.ToLowerInvariant();
        var actorPerms = await _perms.ForMemberAsync(actorId, tenantId, ct);
        try
        {
            return await _db.InSystemAsync<object>(async ctx =>
            {
                var role = await ctx.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == dto.RoleId && r.TenantId == tenantId, ct)
                           ?? throw new AppException(400, "Role not found");
                if (role.IsSystem) throw new AppException(403, "The owner role cannot be assigned to a staff account");
                if (RoleRules.EscalatedPermissions(actorPerms, Array.Empty<string>(), role.Permissions.Select(p => p.PermissionCode)).Count > 0)
                    throw new AppException(403, "You cannot create an account in a role with permissions you do not hold");

                var quotas = await (from t in ctx.Tenants join pl in ctx.Plans on t.PlanId equals pl.Id where t.Id == tenantId select pl.Quotas).FirstOrDefaultAsync(ct);
                if (quotas is not null)
                {
                    var limit = Ecom.Api.Billing.BillingService.ParseQuotas(quotas).Staff;
                    var used = await ctx.Memberships.CountAsync(m => m.TenantId == tenantId && m.Status != MembershipStatus.Disabled, ct);
                    if (used >= limit) throw new AppException(402, $"Your plan allows {limit} staff accounts. Upgrade the plan to add more people.");
                }

                if (await ctx.Users.AnyAsync(u => u.Email == email, ct))
                    throw new AppException(409, "This email already has an account. Use Invite by email for people who already have one.");

                var user = new User { Email = email, PasswordHash = _passwords.Hash(dto.TemporaryPassword), UserType = UserType.TenantUser, MustChangePassword = true };
                ctx.Users.Add(user);
                ctx.Memberships.Add(new Membership { UserId = user.Id, TenantId = tenantId, RoleId = role.Id });
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorId, "staff.created", new { email, roleId = role.Id }));
                return new { status = "created", email };
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "This email already has an account"); }
    }

    public async Task<object> AcceptAsync(AcceptInvitationRequest dto, CancellationToken ct = default)
    {
        try
        {
            return await _db.InSystemAsync<object>(async ctx =>
            {
                var tokenHash = TokenUtil.Hash(dto.Token);
                var inv = await ctx.Invitations.FirstOrDefaultAsync(i => i.TokenHash == tokenHash, ct);
                if (inv is null || inv.AcceptedAt != null || inv.RevokedAt != null || inv.ExpiresAt < DateTime.UtcNow)
                    throw new AppException(400, InvalidInvite);

                var tenant = await ctx.Tenants.FirstOrDefaultAsync(t => t.Id == inv.TenantId, ct);
                if (tenant is null || tenant.Status is TenantStatus.Closed or TenantStatus.Terminating or TenantStatus.Rejected)
                    throw new AppException(400, InvalidInvite);

                var user = await ctx.Users.FirstOrDefaultAsync(u => u.Email == inv.Email, ct);
                if (user is not null)
                {
                    if (user.UserType != UserType.TenantUser) throw new AppException(400, "This account type cannot join as staff");
                }
                else
                {
                    if (string.IsNullOrEmpty(dto.Password)) throw new AppException(400, "A password is required to create your account");
                    user = new User
                    {
                        Email = inv.Email,
                        PasswordHash = _passwords.Hash(dto.Password),
                        UserType = UserType.TenantUser,
                        EmailVerifiedAt = DateTime.UtcNow, // the invitation email proves ownership
                    };
                    ctx.Users.Add(user);
                }

                // Atomic claim so one token cannot be redeemed twice by concurrent requests.
                DateTime? now = DateTime.UtcNow;
                var claimed = await ctx.Invitations
                    .Where(i => i.Id == inv.Id && i.AcceptedAt == null && i.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, now), ct);
                if (claimed == 0) throw new AppException(400, InvalidInvite);

                ctx.Memberships.Add(new Membership { UserId = user.Id, TenantId = inv.TenantId, RoleId = inv.RoleId });
                ctx.AuditLogs.Add(AuditLog.Create(inv.TenantId, user.Id, "staff.joined", new { invitationId = inv.Id }));
                return new { tenantId = inv.TenantId };
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            throw new AppException(409, "This account is already a member of the store");
        }
    }

    public async Task<object> UpdateAsync(Guid tenantId, Guid actorId, Guid membershipId, UpdateStaffRequest dto, CancellationToken ct = default)
    {
        if (dto.RoleId is null && dto.Status is null) throw new AppException(400, "Nothing to update");
        if (dto.Status == MembershipStatus.Invited) throw new AppException(400, "Status must be Active or Disabled");
        var actorPerms = await _perms.ForMemberAsync(actorId, tenantId, ct);

        return await _db.InTenantAsync<object>(tenantId, async ctx =>
        {
            var m = await ctx.Memberships.Include(x => x.Role).ThenInclude(r => r.Permissions)
                        .FirstOrDefaultAsync(x => x.Id == membershipId, ct)
                    ?? throw new AppException(404, "Member not found");

            if (m.UserId == actorId) throw new AppException(403, "You cannot modify your own membership");
            if (m.Role.IsSystem) throw new AppException(403, "The owner membership cannot be modified");

            if (RoleRules.EscalatedPermissions(actorPerms, Array.Empty<string>(), m.Role.Permissions.Select(p => p.PermissionCode)).Count > 0)
                throw new AppException(403, "You cannot modify a member who holds permissions you do not hold");

            if (dto.RoleId is { } newRoleId && newRoleId != m.RoleId)
            {
                var next = await ctx.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == newRoleId, ct)
                           ?? throw new AppException(400, "Role not found");
                if (next.IsSystem) throw new AppException(403, "The owner role cannot be assigned");
                if (RoleRules.EscalatedPermissions(actorPerms, Array.Empty<string>(), next.Permissions.Select(p => p.PermissionCode)).Count > 0)
                    throw new AppException(403, "You cannot assign a role with permissions you do not hold");
                m.RoleId = newRoleId;
            }

            if (dto.Status is { } status)
            {
                m.Status = status;
                if (status == MembershipStatus.Disabled)
                {
                    // Permissions are read from the database on every request, so access ends immediately;
                    // revoking refresh tokens also stops the member from minting new access tokens.
                    DateTime? now = DateTime.UtcNow;
                    await ctx.RefreshTokens
                        .Where(t => t.UserId == m.UserId && t.TenantId == tenantId && t.RevokedAt == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
                }
            }

            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorId, "staff.updated",
                new { membershipId, roleId = dto.RoleId, status = dto.Status?.ToString() }));
            return new { membershipId };
        }, ct);
    }
}
