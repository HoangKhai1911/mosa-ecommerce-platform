using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Api.Orders;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Promotions;

public sealed class CouponRequest : IValidatableObject
{
    [Required, RegularExpression(@"^[A-Za-z0-9_-]{3,40}$", ErrorMessage = "Code: 3-40 letters, digits, - _")] public string Code { get; init; } = "";
    public CouponKind Kind { get; init; }
    [Range(1, 100_000_000_000)] public long Value { get; init; }
    [Range(0, 100_000_000_000)] public long MinSubtotalVnd { get; init; }
    [Range(1, 100_000_000_000)] public long? MaxDiscountVnd { get; init; }
    [Range(1, 100_000_000)] public int? UsageLimit { get; init; }
    public DateTime? StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public bool IsActive { get; init; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (Kind == CouponKind.Percent && Value > 100) yield return new ValidationResult("Percent must be 1-100", new[] { nameof(Value) });
        if (StartsAt is { } s && EndsAt is { } e && e <= s) yield return new ValidationResult("EndsAt must be after StartsAt", new[] { nameof(EndsAt) });
    }
}

public sealed record CouponDto(Guid Id, string Code, CouponKind Kind, long Value, long MinSubtotalVnd, long? MaxDiscountVnd,
    int? UsageLimit, int UsedCount, DateTime? StartsAt, DateTime? EndsAt, bool IsActive);

public sealed class StoreSettingsRequest
{
    [Range(0d, 10_000_000d)] public long ShippingFlatFeeVnd { get; init; }
    [Range(0, 100_000_000_000)] public long? FreeShippingThresholdVnd { get; init; }
    [Range(5, 1440)] public int ReservationMinutes { get; init; } = 30;
    [Range(1, 336)] public int CodHoldHours { get; init; } = 48;
}

public sealed class PromotionsService
{
    private readonly ITenantDb _db;
    public PromotionsService(ITenantDb db) => _db = db;

    public Task<List<CouponDto>> ListAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, ctx => ctx.Coupons.AsNoTracking().OrderByDescending(c => c.Id)
            .Select(c => new CouponDto(c.Id, c.Code, c.Kind, c.Value, c.MinSubtotalVnd, c.MaxDiscountVnd, c.UsageLimit, c.UsedCount, c.StartsAt, c.EndsAt, c.IsActive))
            .ToListAsync(ct), ct);

    public async Task<CouponDto> CreateAsync(Guid tenantId, Guid actor, CouponRequest dto, CancellationToken ct)
    {
        try
        {
            return await _db.InTenantAsync(tenantId, ctx =>
            {
                var c = new Coupon
                {
                    TenantId = tenantId, Code = dto.Code.Trim().ToUpperInvariant(), Kind = dto.Kind, Value = dto.Value,
                    MinSubtotalVnd = dto.MinSubtotalVnd, MaxDiscountVnd = dto.MaxDiscountVnd, UsageLimit = dto.UsageLimit,
                    StartsAt = dto.StartsAt?.ToUniversalTime(), EndsAt = dto.EndsAt?.ToUniversalTime(), IsActive = dto.IsActive,
                };
                ctx.Coupons.Add(c);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "coupon.created", new { c.Id, c.Code }));
                return Task.FromResult(ToDto(c));
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "Coupon code already exists"); }
    }

    /// <summary>Only the switch can change after creation: editing amounts would silently alter promises already made.</summary>
    public Task<CouponDto> SetActiveAsync(Guid tenantId, Guid actor, Guid id, bool active, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var c = await ctx.Coupons.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Coupon not found");
            c.IsActive = active;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "coupon.active", new { id, active }));
            return ToDto(c);
        }, ct);

    public Task<StoreSettings> GetSettingsAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, ctx => CheckoutService.GetSettingsAsync(ctx, ct), ct);

    public async Task<StoreSettings> SaveSettingsAsync(Guid tenantId, Guid actor, StoreSettingsRequest dto, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await _db.InTenantAsync(tenantId, async ctx =>
                {
                    var s = await ctx.StoreSettings.FirstOrDefaultAsync(ct);
                    if (s is null) { s = new StoreSettings { TenantId = tenantId }; ctx.StoreSettings.Add(s); }
                    s.ShippingFlatFeeVnd = dto.ShippingFlatFeeVnd;
                    s.FreeShippingThresholdVnd = dto.FreeShippingThresholdVnd;
                    s.ReservationMinutes = dto.ReservationMinutes;
                    s.CodHoldHours = dto.CodHoldHours;
                    ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "settings.updated", dto));
                    return s;
                }, ct);
            }
            catch (DbUpdateException e) when (attempt == 0 && SqlErrors.IsUniqueViolation(e)) { }
        }
    }

    private static CouponDto ToDto(Coupon c) => new(c.Id, c.Code, c.Kind, c.Value, c.MinSubtotalVnd, c.MaxDiscountVnd, c.UsageLimit, c.UsedCount, c.StartsAt, c.EndsAt, c.IsActive);
}

[ApiController]
[Route("api")]
public sealed class PromotionsController : ControllerBase
{
    private readonly PromotionsService _svc;
    public PromotionsController(PromotionsService svc) => _svc = svc;

    [HttpGet("coupons"), RequireAnyPermissions("promotion.read", Permissions.PromotionManage)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _svc.ListAsync(User.RequireTenantId(), ct));

    [HttpPost("coupons"), RequirePermissions(Permissions.PromotionManage)]
    public async Task<IActionResult> Create(CouponRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPost("coupons/{id:guid}/activate"), RequirePermissions(Permissions.PromotionManage)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct) =>
        Ok(await _svc.SetActiveAsync(User.RequireTenantId(), User.UserId(), id, true, ct));

    [HttpPost("coupons/{id:guid}/deactivate"), RequirePermissions(Permissions.PromotionManage)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct) =>
        Ok(await _svc.SetActiveAsync(User.RequireTenantId(), User.UserId(), id, false, ct));

    [HttpGet("store-settings"), RequirePermissions(Permissions.CompanyRead)]
    public async Task<IActionResult> GetSettings(CancellationToken ct) => Ok(await _svc.GetSettingsAsync(User.RequireTenantId(), ct));

    [HttpPut("store-settings"), RequirePermissions(Permissions.CompanyWrite)]
    public async Task<IActionResult> PutSettings(StoreSettingsRequest dto, CancellationToken ct) =>
        Ok(await _svc.SaveSettingsAsync(User.RequireTenantId(), User.UserId(), dto, ct));
}
