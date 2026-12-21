using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Api.Orders;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Delivery;

public sealed class DeliveryZoneRequest : IValidatableObject
{
    [Required, MaxLength(80)] public string Name { get; init; } = "";
    /// <summary>Place names separated by commas, for example "Hồ Chí Minh, HCM, Sài Gòn". "*" means everywhere.</summary>
    [Required, MaxLength(500)] public string Keywords { get; init; } = "";
    [Range(0, 60)] public int MinDays { get; init; }
    [Range(0, 60)] public int MaxDays { get; init; }
    [Range(0, 1000)] public int SortOrder { get; init; }
    public bool IsActive { get; init; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (MaxDays < MinDays) yield return new ValidationResult("MaxDays must not be less than MinDays", new[] { nameof(MaxDays) });
    }
}

public sealed class DeliverySettingsRequest
{
    [Range(0, 23)] public int? CutoffHour { get; init; }
    [MaxLength(200)] public string? Window { get; init; }
}

public sealed record DeliveryZoneDto(Guid Id, string Name, string Keywords, int MinDays, int MaxDays, int SortOrder, bool IsActive);
public sealed record DeliveryConfigDto(int? CutoffHour, string? Window, IReadOnlyList<DeliveryZoneDto> Zones);

public sealed class DeliveryService
{
    private const int MaxZones = 30;
    private readonly ITenantDb _db;
    public DeliveryService(ITenantDb db) => _db = db;

    public Task<DeliveryConfigDto> GetAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var s = await CheckoutService.GetSettingsAsync(ctx, ct);
            var zones = await ctx.DeliveryZones.AsNoTracking().OrderBy(z => z.SortOrder).ThenBy(z => z.Name).ToListAsync(ct);
            return new DeliveryConfigDto(s.DeliveryCutoffHour, s.DeliveryWindow, zones.Select(ToDto).ToList());
        }, ct);

    public async Task<DeliveryConfigDto> SaveSettingsAsync(Guid tenantId, Guid actor, DeliverySettingsRequest dto, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await _db.InTenantAsync(tenantId, async ctx =>
                {
                    var s = await ctx.StoreSettings.FirstOrDefaultAsync(ct);
                    if (s is null) { s = new StoreSettings { TenantId = tenantId }; ctx.StoreSettings.Add(s); }
                    s.DeliveryCutoffHour = dto.CutoffHour;
                    s.DeliveryWindow = string.IsNullOrWhiteSpace(dto.Window) ? null : dto.Window.Trim();
                    ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "delivery.settings", dto));
                    return true;
                }, ct);
                break;
            }
            catch (DbUpdateException e) when (attempt == 0 && SqlErrors.IsUniqueViolation(e)) { }
        }
        return await GetAsync(tenantId, ct);
    }

    public Task<DeliveryZoneDto> CreateZoneAsync(Guid tenantId, Guid actor, DeliveryZoneRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            if (await ctx.DeliveryZones.CountAsync(ct) >= MaxZones)
                throw new AppException(400, $"A store can have at most {MaxZones} delivery zones");
            var zone = new DeliveryZone { TenantId = tenantId };
            Apply(zone, dto);
            ctx.DeliveryZones.Add(zone);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "delivery.zone.created", new { zone.Id, zone.Name }));
            return ToDto(zone);
        }, ct);

    public Task<DeliveryZoneDto> UpdateZoneAsync(Guid tenantId, Guid actor, Guid id, DeliveryZoneRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var zone = await ctx.DeliveryZones.FirstOrDefaultAsync(z => z.Id == id, ct) ?? throw new AppException(404, "Delivery zone not found");
            Apply(zone, dto);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "delivery.zone.updated", new { zone.Id, zone.Name }));
            return ToDto(zone);
        }, ct);

    public Task DeleteZoneAsync(Guid tenantId, Guid actor, Guid id, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var zone = await ctx.DeliveryZones.FirstOrDefaultAsync(z => z.Id == id, ct) ?? throw new AppException(404, "Delivery zone not found");
            ctx.DeliveryZones.Remove(zone);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "delivery.zone.deleted", new { zone.Id, zone.Name }));
            return true;
        }, ct);

    /// <summary>What the store promises for an address if it were ordered at <paramref name="orderedAtUtc"/>. Used by the assistant and by staff to test their zones.</summary>
    public Task<DeliveryEstimate> EstimateAsync(Guid tenantId, string? address, DateTime orderedAtUtc, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var s = await CheckoutService.GetSettingsAsync(ctx, ct);
            var zones = await ctx.DeliveryZones.AsNoTracking().Where(z => z.IsActive)
                .OrderBy(z => z.SortOrder).ThenBy(z => z.Name)
                .Select(z => new ZoneRule(z.Name, z.Keywords, z.MinDays, z.MaxDays)).ToListAsync(ct);
            return DeliveryEstimator.Estimate(zones, s.DeliveryCutoffHour, s.DeliveryWindow, address, orderedAtUtc);
        }, ct);

    private static void Apply(DeliveryZone zone, DeliveryZoneRequest dto)
    {
        var keywords = dto.Keywords.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (keywords.Count == 0) throw new AppException(400, "Add at least one place name, or * for everywhere");
        var joined = string.Join(", ", keywords);
        if (joined.Length > 500) throw new AppException(400, "The place names are too long (500 characters at most)");
        zone.Name = dto.Name.Trim();
        zone.Keywords = joined;
        zone.MinDays = dto.MinDays;
        zone.MaxDays = dto.MaxDays;
        zone.SortOrder = dto.SortOrder;
        zone.IsActive = dto.IsActive;
    }

    private static DeliveryZoneDto ToDto(DeliveryZone z) => new(z.Id, z.Name, z.Keywords, z.MinDays, z.MaxDays, z.SortOrder, z.IsActive);
}

[ApiController]
[Route("api/delivery")]
public sealed class DeliveryController : ControllerBase
{
    private readonly DeliveryService _svc;
    public DeliveryController(DeliveryService svc) => _svc = svc;

    [HttpGet, RequirePermissions(Permissions.CompanyRead)]
    public async Task<IActionResult> Get(CancellationToken ct) => Ok(await _svc.GetAsync(User.RequireTenantId(), ct));

    [HttpPut("settings"), RequirePermissions(Permissions.CompanyWrite)]
    public async Task<IActionResult> PutSettings(DeliverySettingsRequest dto, CancellationToken ct) =>
        Ok(await _svc.SaveSettingsAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPost("zones"), RequirePermissions(Permissions.CompanyWrite)]
    public async Task<IActionResult> CreateZone(DeliveryZoneRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateZoneAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPut("zones/{id:guid}"), RequirePermissions(Permissions.CompanyWrite)]
    public async Task<IActionResult> UpdateZone(Guid id, DeliveryZoneRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateZoneAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));

    [HttpDelete("zones/{id:guid}"), RequirePermissions(Permissions.CompanyWrite)]
    public async Task<IActionResult> DeleteZone(Guid id, CancellationToken ct)
    {
        await _svc.DeleteZoneAsync(User.RequireTenantId(), User.UserId(), id, ct);
        return NoContent();
    }

    /// <summary>Lets staff test their zones: what a customer with this address would be told right now.</summary>
    [HttpGet("estimate"), RequirePermissions(Permissions.CompanyRead)]
    public async Task<IActionResult> Estimate([FromQuery] string address, CancellationToken ct) =>
        Ok(await _svc.EstimateAsync(User.RequireTenantId(), address, DateTime.UtcNow, ct));
}
