using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Ecom.Api.Tenants;

public sealed class TransitionRequest
{
    public TenantStatus To { get; init; }
    [MaxLength(1000)] public string? Reason { get; init; }
}

public sealed class LifecycleRequest
{
    [MaxLength(1000)] public string? Reason { get; init; }
}

[ApiController]
[Route("api")]
public sealed class TenantsController : ControllerBase
{
    private readonly TenantsService _tenants;

    public TenantsController(TenantsService tenants) => _tenants = tenants;

    // The tenant id is always read from the verified token, never from the URL or body.
    [HttpGet("tenant/me")]
    [RequirePermissions(Permissions.CompanyRead)]
    public async Task<IActionResult> Me(CancellationToken ct) =>
        Ok(await _tenants.GetMineAsync(User.RequireTenantId(), ct));

    [HttpPost("tenant/submit")]
    [RequirePermissions(Permissions.CompanyWrite)]
    public async Task<IActionResult> Submit(CancellationToken ct) =>
        Ok(await _tenants.TransitionAsync(User.RequireTenantId(), TenantStatus.Submitted, User.UserId(), null, ct));

    [HttpGet("admin/tenants")]
    [RequirePermissions(Permissions.PlatformTenantReview)]
    public async Task<IActionResult> AdminList([FromQuery] TenantStatus? status, [FromQuery] string? q, CancellationToken ct) =>
        Ok(await _tenants.ListAllAsync(status, q, ct));

    [HttpPost("admin/tenants/{id:guid}/transition")]
    [RequirePermissions(Permissions.PlatformTenantReview)]
    public async Task<IActionResult> AdminTransition(Guid id, TransitionRequest dto, CancellationToken ct)
    {
        // Suspend/terminate need their own permission and endpoints; do not allow them through the review route.
        if (dto.To is TenantStatus.Suspended or TenantStatus.Terminating or TenantStatus.Closed)
            throw new AppException(400, "Use the dedicated suspend, reactivate, terminate and close endpoints");
        return Ok(await _tenants.TransitionAsync(id, dto.To, User.UserId(), dto.Reason, ct, exceptFrom: TenantStatus.Suspended));
    }

    /// <summary>Stops the storefront (customers cannot browse or buy). Staff can still sign in. Reversible with reactivate.</summary>
    [HttpPost("admin/tenants/{id:guid}/suspend")]
    [RequirePermissions(Permissions.PlatformTenantSuspend)]
    public async Task<IActionResult> Suspend(Guid id, LifecycleRequest dto, CancellationToken ct) =>
        Ok(await _tenants.TransitionAsync(id, TenantStatus.Suspended, User.UserId(), dto.Reason, ct));

    [HttpPost("admin/tenants/{id:guid}/reactivate")]
    [RequirePermissions(Permissions.PlatformTenantSuspend)]
    public async Task<IActionResult> Reactivate(Guid id, LifecycleRequest dto, CancellationToken ct) =>
        Ok(await _tenants.TransitionAsync(id, TenantStatus.Active, User.UserId(), dto.Reason, ct, onlyFrom: TenantStatus.Suspended));

    /// <summary>Starts closing the store for good. Not reversible by the platform: it can only move on to closed.</summary>
    [HttpPost("admin/tenants/{id:guid}/terminate")]
    [RequirePermissions(Permissions.PlatformTenantSuspend)]
    public async Task<IActionResult> Terminate(Guid id, LifecycleRequest dto, CancellationToken ct) =>
        Ok(await _tenants.TransitionAsync(id, TenantStatus.Terminating, User.UserId(), dto.Reason, ct));

    [HttpPost("admin/tenants/{id:guid}/close")]
    [RequirePermissions(Permissions.PlatformTenantSuspend)]
    public async Task<IActionResult> Close(Guid id, LifecycleRequest dto, CancellationToken ct) =>
        Ok(await _tenants.TransitionAsync(id, TenantStatus.Closed, User.UserId(), dto.Reason, ct));
}
