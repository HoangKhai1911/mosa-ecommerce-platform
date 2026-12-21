using Ecom.Api.Auth;
using Ecom.Api.Common;
using Ecom.Api.Roles;
using Ecom.Api.Staff;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>Requires the setup step to have run (permission catalog rows must exist for the foreign keys).</summary>
public sealed class RolesStaffTests : IAsyncLifetime
{
    private sealed class CapturingMailer : IMailer
    {
        public List<(string To, string Body)> Sent { get; } = new();
        public Task SendAsync(string to, string subject, string body) { Sent.Add((to, body)); return Task.CompletedTask; }
    }

    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly CapturingMailer _mailer = new();
    private readonly string _stamp = Guid.NewGuid().ToString("N")[..8];
    private readonly RolesService _roles;
    private readonly StaffService _staff;
    private readonly PermissionService _perms;

    private Guid _tenantId, _managerId, _ownerRoleId, _managerRoleId;

    public RolesStaffTests()
    {
        _perms = new PermissionService(_db);
        _roles = new RolesService(_db, _perms);
        _staff = new StaffService(_db, _perms, _mailer, new PasswordService(), new ConfigurationBuilder().Build());
    }

    public async Task InitializeAsync()
    {
        (_tenantId, _managerId, _ownerRoleId, _managerRoleId) = await _db.InSystemAsync(ctx =>
        {
            var tenant = new Tenant { Slug = $"rs-{_stamp}", Name = "rs" };
            var owner = new Role { TenantId = tenant.Id, Name = "Owner", IsSystem = true };
            var manager = new Role { TenantId = tenant.Id, Name = "Manager" };
            var user = new User { Email = $"mgr-{_stamp}@example.test", PasswordHash = "x", UserType = UserType.TenantUser };
            ctx.Tenants.Add(tenant);
            ctx.Roles.AddRange(owner, manager);
            ctx.RolePermissions.AddRange(new[] { Permissions.RoleManage, Permissions.StaffManage, "product.read" }.Select(code =>
                new RolePermission { RoleId = manager.Id, TenantId = tenant.Id, PermissionCode = code }));
            ctx.Users.Add(user);
            ctx.Memberships.Add(new Membership { UserId = user.Id, TenantId = tenant.Id, RoleId = manager.Id });
            return Task.FromResult((tenant.Id, user.Id, owner.Id, manager.Id));
        });
    }

    public Task DisposeAsync() =>
        _db.InSystemAsync(async ctx =>
        {
            await ctx.Tenants.Where(t => t.Id == _tenantId).ExecuteDeleteAsync();
            await ctx.Users.Where(u => u.Email.EndsWith($"-{_stamp}@example.test")).ExecuteDeleteAsync();
            return true;
        });

    [IntegrationFact]
    public async Task Manager_can_create_a_role_within_their_own_permissions()
    {
        var created = await _roles.CreateAsync(_tenantId, _managerId,
            new CreateRoleRequest { Name = "Viewer", Permissions = new() { "product.read" } });
        Assert.NotNull(created);
    }

    [IntegrationFact]
    public async Task Manager_cannot_create_a_role_with_permissions_they_do_not_hold()
    {
        var ex = await Assert.ThrowsAsync<AppException>(() => _roles.CreateAsync(_tenantId, _managerId,
            new CreateRoleRequest { Name = "Evil", Permissions = new() { "refund.approve" } }));
        Assert.Equal(403, ex.Status);
    }

    [IntegrationFact]
    public async Task System_roles_cannot_be_edited_or_deleted()
    {
        var edit = await Assert.ThrowsAsync<AppException>(() =>
            _roles.UpdateAsync(_tenantId, _managerId, _ownerRoleId, new UpdateRoleRequest { Name = "Hacked" }));
        var delete = await Assert.ThrowsAsync<AppException>(() => _roles.RemoveAsync(_tenantId, _managerId, _ownerRoleId));
        Assert.Equal(403, edit.Status);
        Assert.Equal(403, delete.Status);
    }

    [IntegrationFact]
    public async Task A_role_still_in_use_cannot_be_deleted()
    {
        var ex = await Assert.ThrowsAsync<AppException>(() => _roles.RemoveAsync(_tenantId, _managerId, _managerRoleId));
        Assert.Equal(409, ex.Status);
    }

    [IntegrationFact]
    public async Task Nobody_can_be_invited_into_the_owner_role()
    {
        var ex = await Assert.ThrowsAsync<AppException>(() => _staff.InviteAsync(_tenantId, _managerId,
            new InviteStaffRequest { Email = $"x-{_stamp}@example.test", RoleId = _ownerRoleId }));
        Assert.Equal(403, ex.Status);
    }

    [IntegrationFact]
    public async Task Invite_then_accept_creates_a_membership_and_the_token_works_once()
    {
        var email = $"new-{_stamp}@example.test";
        await _roles.CreateAsync(_tenantId, _managerId, new CreateRoleRequest { Name = "Viewer", Permissions = new() { "product.read" } });
        var viewerId = await _db.InTenantAsync(_tenantId, ctx => ctx.Roles.Where(r => r.Name == "Viewer").Select(r => r.Id).FirstAsync());

        await _staff.InviteAsync(_tenantId, _managerId, new InviteStaffRequest { Email = email, RoleId = viewerId });
        var token = Regex.Match(_mailer.Sent.Single(m => m.To == email).Body, @"token=([\w-]+)").Groups[1].Value;

        await Assert.ThrowsAsync<AppException>(() => _staff.AcceptAsync(new AcceptInvitationRequest { Token = token })); // needs a password
        await _staff.AcceptAsync(new AcceptInvitationRequest { Token = token, Password = "a-very-long-password-1" });
        await Assert.ThrowsAsync<AppException>(() =>
            _staff.AcceptAsync(new AcceptInvitationRequest { Token = token, Password = "a-very-long-password-1" })); // single use

        var joined = await _db.InTenantAsync(_tenantId, ctx =>
            ctx.Memberships.AnyAsync(m => m.User.Email == email && m.Role.Name == "Viewer"));
        Assert.True(joined);
    }

    [IntegrationFact]
    public async Task Manager_cannot_modify_their_own_membership()
    {
        var membershipId = await _db.InTenantAsync(_tenantId, ctx =>
            ctx.Memberships.Where(m => m.UserId == _managerId).Select(m => m.Id).FirstAsync());
        var ex = await Assert.ThrowsAsync<AppException>(() => _staff.UpdateAsync(_tenantId, _managerId, membershipId,
            new UpdateStaffRequest { Status = MembershipStatus.Disabled }));
        Assert.Equal(403, ex.Status);
    }

    [IntegrationFact]
    public async Task Disabling_a_member_removes_their_permissions_immediately()
    {
        var email = $"new-{_stamp}@example.test";
        await _roles.CreateAsync(_tenantId, _managerId, new CreateRoleRequest { Name = "Viewer", Permissions = new() { "product.read" } });
        var viewerId = await _db.InTenantAsync(_tenantId, ctx => ctx.Roles.Where(r => r.Name == "Viewer").Select(r => r.Id).FirstAsync());
        await _staff.InviteAsync(_tenantId, _managerId, new InviteStaffRequest { Email = email, RoleId = viewerId });
        var token = Regex.Match(_mailer.Sent.Single(m => m.To == email).Body, @"token=([\w-]+)").Groups[1].Value;
        await _staff.AcceptAsync(new AcceptInvitationRequest { Token = token, Password = "a-very-long-password-1" });

        var (memberId, userId) = await _db.InTenantAsync(_tenantId, async ctx =>
        {
            var m = await ctx.Memberships.Where(x => x.User.Email == email).Select(x => new { x.Id, x.UserId }).FirstAsync();
            return (m.Id, m.UserId);
        });
        Assert.Contains("product.read", await _perms.ForMemberAsync(userId, _tenantId));

        await _staff.UpdateAsync(_tenantId, _managerId, memberId, new UpdateStaffRequest { Status = MembershipStatus.Disabled });
        Assert.Empty(await _perms.ForMemberAsync(userId, _tenantId));
    }

    [IntegrationFact]
    public async Task The_team_list_and_the_per_person_history_show_who_did_what()
    {
        var other = $"other-{_stamp}@example.test";
        var (otherUser, otherMembership) = await _db.InSystemAsync(ctx =>
        {
            var u = new User { Email = other, PasswordHash = "x", UserType = UserType.TenantUser };
            var m = new Membership { UserId = u.Id, TenantId = _tenantId, RoleId = _managerRoleId };
            ctx.Users.Add(u);
            ctx.Memberships.Add(m);
            return Task.FromResult((u.Id, m.Id));
        });
        await _db.InTenantAsync(_tenantId, ctx =>
        {
            ctx.AuditLogs.Add(AuditLog.Create(_tenantId, _managerId, StaffService.SignInAction));
            ctx.AuditLogs.Add(AuditLog.Create(_tenantId, _managerId, "product.updated", new { id = 1 }));
            ctx.AuditLogs.Add(AuditLog.Create(_tenantId, otherUser, "coupon.created", new { code = "X" }));
            return Task.FromResult(true);
        });

        var team = JsonSerializer.SerializeToElement(await _staff.ListAsync(_tenantId), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var manager = team.EnumerateArray().Single(r => r.GetProperty("email").GetString() == $"mgr-{_stamp}@example.test");
        var colleague = team.EnumerateArray().Single(r => r.GetProperty("email").GetString() == other);
        Assert.Equal(JsonValueKind.String, manager.GetProperty("lastSignInAt").ValueKind);   // signed in
        Assert.Equal(1, manager.GetProperty("actionsLast7Days").GetInt32());                  // the sign-in itself is not counted as work
        Assert.Equal(JsonValueKind.Null, colleague.GetProperty("lastSignInAt").ValueKind);   // never signed in
        Assert.Equal(1, colleague.GetProperty("actionsLast7Days").GetInt32());
        Assert.Equal(JsonValueKind.String, colleague.GetProperty("lastActiveAt").ValueKind);

        var history = await _staff.ActivityAsync(_tenantId, otherMembership, 1, 20);
        Assert.Equal(1, history.Total);
        Assert.Equal("coupon.created", history.Items.Single().Action);
        Assert.Equal(other, history.Items.Single().Actor);

        var missing = await Assert.ThrowsAsync<AppException>(() => _staff.ActivityAsync(_tenantId, Guid.NewGuid(), 1, 20));
        Assert.Equal(404, missing.Status);
    }
}
