using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecom.Api.Staff;

[ApiController]
[Route("api/staff")]
public sealed class StaffController : ControllerBase
{
    private readonly StaffService _staff;

    public StaffController(StaffService staff) => _staff = staff;

    [HttpGet]
    [RequirePermissions(Permissions.StaffManage)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _staff.ListAsync(User.RequireTenantId(), ct));

    /// <summary>What one team member has done in this store, newest first.</summary>
    [HttpGet("{membershipId:guid}/activity")]
    [RequirePermissions(Permissions.StaffManage)]
    public async Task<IActionResult> Activity(Guid membershipId, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _staff.ActivityAsync(User.RequireTenantId(), membershipId, page, pageSize, ct));

    [HttpPost("invitations")]
    [RequirePermissions(Permissions.StaffManage)]
    public async Task<IActionResult> Invite(InviteStaffRequest dto, CancellationToken ct) =>
        Ok(await _staff.InviteAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPost]
    [RequirePermissions(Permissions.StaffManage)]
    public async Task<IActionResult> Create(CreateStaffRequest dto, CancellationToken ct) =>
        Ok(await _staff.CreateAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [AllowAnonymous, EnableRateLimiting("accept-invite")]
    [HttpPost("invitations/accept")]
    public async Task<IActionResult> Accept(AcceptInvitationRequest dto, CancellationToken ct) =>
        Ok(await _staff.AcceptAsync(dto, ct));

    [HttpPatch("{membershipId:guid}")]
    [RequirePermissions(Permissions.StaffManage)]
    public async Task<IActionResult> Update(Guid membershipId, UpdateStaffRequest dto, CancellationToken ct) =>
        Ok(await _staff.UpdateAsync(User.RequireTenantId(), User.UserId(), membershipId, dto, ct));
}
