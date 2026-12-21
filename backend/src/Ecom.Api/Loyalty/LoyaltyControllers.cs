using Ecom.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace Ecom.Api.Loyalty;

/// <summary>Staff side: program settings, tiers, customer overview and manual point adjustments.</summary>
[ApiController]
[Route("api/loyalty")]
public sealed class LoyaltyController : ControllerBase
{
    private readonly LoyaltyService _svc;
    public LoyaltyController(LoyaltyService svc) => _svc = svc;

    [HttpGet("config"), RequirePermissions("loyalty.read")]
    public async Task<IActionResult> GetConfig(CancellationToken ct) => Ok(await _svc.GetConfigAsync(User.RequireTenantId(), ct));

    [HttpPut("config"), RequirePermissions("loyalty.manage")]
    public async Task<IActionResult> SetConfig(LoyaltyConfigRequest dto, CancellationToken ct) =>
        Ok(await _svc.SetConfigAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpGet("tiers"), RequirePermissions("loyalty.read")]
    public async Task<IActionResult> Tiers(CancellationToken ct) => Ok(await _svc.ListTiersAsync(User.RequireTenantId(), ct));

    [HttpPost("tiers"), RequirePermissions("loyalty.manage")]
    public async Task<IActionResult> CreateTier(TierRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateTierAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPut("tiers/{id:guid}"), RequirePermissions("loyalty.manage")]
    public async Task<IActionResult> UpdateTier(Guid id, TierRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateTierAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));

    [HttpDelete("tiers/{id:guid}"), RequirePermissions("loyalty.manage")]
    public async Task<IActionResult> DeleteTier(Guid id, CancellationToken ct)
    {
        await _svc.DeleteTierAsync(User.RequireTenantId(), User.UserId(), id, ct);
        return NoContent();
    }

    [HttpGet("customers"), RequirePermissions("loyalty.read")]
    public async Task<IActionResult> Customers([FromQuery] string? q, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.ListCustomersAsync(User.RequireTenantId(), q, page, pageSize, ct));

    [HttpPost("customers/{accountId:guid}/adjust"), RequirePermissions("loyalty.adjust")]
    public async Task<IActionResult> Adjust(Guid accountId, AdjustPointsRequest dto, CancellationToken ct) =>
        Ok(new { pointsBalance = await _svc.AdjustAsync(User.RequireTenantId(), User.UserId(), accountId, dto, ct) });
}

/// <summary>Customer side: own tier, points and history.</summary>
[ApiController]
[Route("api")]
[RequireCustomer, RequireActiveTenant]
public sealed class MyLoyaltyController : ControllerBase
{
    private readonly LoyaltyService _svc;
    public MyLoyaltyController(LoyaltyService svc) => _svc = svc;

    [HttpGet("my/loyalty")]
    public async Task<IActionResult> Mine(CancellationToken ct) => Ok(await _svc.GetMineAsync(User.RequireTenantId(), User.UserId(), ct));
}
