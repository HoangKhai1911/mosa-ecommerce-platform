using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Inventory;

public sealed class CreateWarehouseRequest
{
    [Required, MinLength(1), MaxLength(120)] public string Name { get; init; } = "";
    public Guid? BranchId { get; init; }
}

public sealed class UpdateWarehouseRequest
{
    [MinLength(1), MaxLength(120)] public string? Name { get; init; }
    /// <summary>Send the empty GUID to detach the warehouse from its branch.</summary>
    public Guid? BranchId { get; init; }
    public bool? IsActive { get; init; }
}

public sealed class TransferStockRequest
{
    public Guid VariantId { get; init; }
    public Guid FromWarehouseId { get; init; }
    public Guid ToWarehouseId { get; init; }
    [Range(1, 1_000_000)] public int Quantity { get; init; }
    [MaxLength(500)] public string? Note { get; init; }
}

public sealed record WarehouseDto(Guid Id, string Name, bool IsDefault, bool IsActive, Guid? BranchId, string? BranchName, int OnHand, int Reserved);

/// <summary>
/// Warehouses of one store. Orders always reserve from the default warehouse; other warehouses hold stock that staff can
/// move into the default one with a transfer (so it becomes sellable).
/// </summary>
public sealed class WarehousesService
{
    private readonly ITenantDb _db;
    private readonly InventoryService _inventory;
    public WarehousesService(ITenantDb db, InventoryService inventory) { _db = db; _inventory = inventory; }

    public async Task<List<WarehouseDto>> ListAsync(Guid tenantId, CancellationToken ct)
    {
        await _inventory.EnsureDefaultWarehouseAsync(tenantId, ct);
        return await _db.InTenantAsync(tenantId, async ctx =>
        {
            var rows = await ctx.Warehouses.AsNoTracking().OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
                .Select(w => new
                {
                    w.Id, w.Name, w.IsDefault, w.IsActive, w.BranchId,
                    BranchName = ctx.Branches.Where(b => b.Id == w.BranchId).Select(b => b.Name).FirstOrDefault(),
                    OnHand = ctx.InventoryLevels.Where(l => l.WarehouseId == w.Id).Sum(l => (int?)l.OnHand) ?? 0,
                    Reserved = ctx.InventoryLevels.Where(l => l.WarehouseId == w.Id).Sum(l => (int?)l.Reserved) ?? 0,
                }).ToListAsync(ct);
            return rows.Select(w => new WarehouseDto(w.Id, w.Name, w.IsDefault, w.IsActive, w.BranchId, w.BranchName, w.OnHand, w.Reserved)).ToList();
        }, ct);
    }

    public async Task<WarehouseDto> CreateAsync(Guid tenantId, Guid actor, CreateWarehouseRequest dto, CancellationToken ct)
    {
        await _inventory.EnsureDefaultWarehouseAsync(tenantId, ct);
        var id = await _db.InTenantAsync(tenantId, async ctx =>
        {
            if (dto.BranchId is { } bid && !await ctx.Branches.AnyAsync(b => b.Id == bid && b.IsActive, ct))
                throw new AppException(400, "Branch not found or inactive");
            var w = new Warehouse { TenantId = tenantId, Name = dto.Name.Trim(), BranchId = dto.BranchId };
            ctx.Warehouses.Add(w);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "warehouse.created", new { w.Id, w.Name }));
            return w.Id;
        }, ct);
        return (await ListAsync(tenantId, ct)).First(w => w.Id == id);
    }

    public async Task<WarehouseDto> UpdateAsync(Guid tenantId, Guid actor, Guid id, UpdateWarehouseRequest dto, CancellationToken ct)
    {
        await _db.InTenantAsync(tenantId, async ctx =>
        {
            var w = await ctx.Warehouses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Warehouse not found");
            if (dto.Name is { } n) w.Name = n.Trim();
            if (dto.BranchId is { } bid)
            {
                if (bid == Guid.Empty) w.BranchId = null;
                else if (!await ctx.Branches.AnyAsync(b => b.Id == bid && b.IsActive, ct)) throw new AppException(400, "Branch not found or inactive");
                else w.BranchId = bid;
            }
            if (dto.IsActive is { } active && active != w.IsActive)
            {
                if (!active)
                {
                    if (w.IsDefault) throw new AppException(409, "Make another warehouse the default before deactivating this one");
                    if (await ctx.InventoryLevels.AnyAsync(l => l.WarehouseId == id && l.OnHand > 0, ct))
                        throw new AppException(409, "This warehouse still holds stock. Transfer it out first");
                }
                w.IsActive = active;
            }
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "warehouse.updated", new { w.Id, w.Name, w.IsActive }));
            return 0;
        }, ct);
        return (await ListAsync(tenantId, ct)).First(w => w.Id == id);
    }

    /// <summary>Makes a warehouse the default (the one orders reserve from). Both rows change in one UPDATE, so the "one default" index never trips.</summary>
    public async Task<WarehouseDto> MakeDefaultAsync(Guid tenantId, Guid actor, Guid id, CancellationToken ct)
    {
        await _db.InTenantAsync(tenantId, async ctx =>
        {
            var target = await ctx.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw new AppException(404, "Warehouse not found");
            if (!target.IsActive) throw new AppException(409, "An inactive warehouse cannot be the default");
            if (target.IsDefault) return 0;
            // Stock already reserved sits in the old default warehouse; releasing/shipping those orders still needs it.
            var openReservations = await ctx.InventoryLevels.AnyAsync(l => l.Reserved > 0, ct);
            if (openReservations)
                throw new AppException(409, "Some orders still hold reserved stock in the current default warehouse. Try again when they are shipped or cancelled");
            await ctx.Warehouses.Where(w => w.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(w => w.IsDefault, false), ct);
            await ctx.Warehouses.Where(w => w.Id == id).ExecuteUpdateAsync(s => s.SetProperty(w => w.IsDefault, true), ct);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "warehouse.default_changed", new { id }));
            return 0;
        }, ct);
        return (await ListAsync(tenantId, ct)).First(w => w.Id == id);
    }

    public Task<bool> TransferAsync(Guid tenantId, Guid actor, TransferStockRequest dto, CancellationToken ct)
    {
        if (dto.FromWarehouseId == dto.ToWarehouseId) throw new AppException(400, "Choose two different warehouses");
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var warehouses = await ctx.Warehouses.AsNoTracking().Where(w => w.Id == dto.FromWarehouseId || w.Id == dto.ToWarehouseId).ToListAsync(ct);
            var from = warehouses.FirstOrDefault(w => w.Id == dto.FromWarehouseId) ?? throw new AppException(404, "Source warehouse not found");
            var to = warehouses.FirstOrDefault(w => w.Id == dto.ToWarehouseId) ?? throw new AppException(404, "Destination warehouse not found");
            if (!to.IsActive) throw new AppException(409, "The destination warehouse is inactive");
            if (!await ctx.Variants.AnyAsync(v => v.Id == dto.VariantId, ct)) throw new AppException(404, "Variant not found");

            // Take from the source first: the atomic UPDATE refuses to go below the reserved quantity.
            var took = await InventoryOps.TryTransferOutAsync(ctx, tenantId, dto.FromWarehouseId, dto.VariantId, dto.Quantity, actor, dto.Note, ct);
            if (!took) throw new AppException(409, "Not enough free stock in the source warehouse");

            var exists = await ctx.InventoryLevels.AnyAsync(l => l.VariantId == dto.VariantId && l.WarehouseId == dto.ToWarehouseId, ct);
            if (!exists)
            {
                ctx.InventoryLevels.Add(new InventoryLevel { TenantId = tenantId, VariantId = dto.VariantId, WarehouseId = dto.ToWarehouseId });
                await ctx.SaveChangesAsync(ct);
            }
            await InventoryOps.TransferInAsync(ctx, tenantId, dto.ToWarehouseId, dto.VariantId, dto.Quantity, actor, dto.Note, ct);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "inventory.transferred",
                new { dto.VariantId, From = from.Name, To = to.Name, dto.Quantity }));
            return true;
        }, ct);
    }
}

[ApiController]
[Route("api/warehouses")]
public sealed class WarehousesController : ControllerBase
{
    private readonly WarehousesService _svc;
    public WarehousesController(WarehousesService svc) => _svc = svc;

    // Reading needs only product.read so the stock screen can offer a warehouse picker.
    [HttpGet, RequirePermissions("product.read")]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _svc.ListAsync(User.RequireTenantId(), ct));

    [HttpPost, RequirePermissions("warehouse.manage")]
    public async Task<IActionResult> Create(CreateWarehouseRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPatch("{id:guid}"), RequirePermissions("warehouse.manage")]
    public async Task<IActionResult> Update(Guid id, UpdateWarehouseRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));

    [HttpPost("{id:guid}/make-default"), RequirePermissions("warehouse.manage")]
    public async Task<IActionResult> MakeDefault(Guid id, CancellationToken ct) =>
        Ok(await _svc.MakeDefaultAsync(User.RequireTenantId(), User.UserId(), id, ct));

    [HttpPost("transfer"), RequirePermissions("warehouse.manage")]
    public async Task<IActionResult> Transfer(TransferStockRequest dto, CancellationToken ct) =>
        Ok(new { ok = await _svc.TransferAsync(User.RequireTenantId(), User.UserId(), dto, ct) });
}
