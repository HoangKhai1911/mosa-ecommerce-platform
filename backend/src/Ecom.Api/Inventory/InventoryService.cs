using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Inventory;

public sealed class AdjustStockRequest
{
    public Guid VariantId { get; init; }
    /// <summary>Signed change of on-hand quantity (receipt: positive, loss/correction: negative).</summary>
    [Range(-1_000_000, 1_000_000)] public int Delta { get; init; }
    [MaxLength(500)] public string? Note { get; init; }
    /// <summary>Optional; defaults to the default warehouse.</summary>
    public Guid? WarehouseId { get; init; }
}

public sealed record StockRow(Guid VariantId, string Sku, string ProductName, string VariantName, int OnHand, int Reserved, int Available);

public sealed class InventoryService
{
    private readonly ITenantDb _db;
    public InventoryService(ITenantDb db) => _db = db;

    public Task<PageResult<StockRow>> ListAsync(Guid tenantId, string? q, Guid? warehouseId, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize, 100);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var wh = warehouseId ?? await InventoryOps.DefaultWarehouseIdAsync(ctx, ct);
            var query = from v in ctx.Variants.AsNoTracking()
                        join l in ctx.InventoryLevels.Where(x => x.WarehouseId == wh) on v.Id equals l.VariantId into lj
                        from l in lj.DefaultIfEmpty()
                        select new { v.Id, v.Sku, v.Name, ProductName = v.Product!.Name, OnHand = (int?)l.OnHand, Reserved = (int?)l.Reserved };
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Paging.LikeContains(q.Trim());
                var nameLike = Paging.FoldedLike(q);
                query = query.Where(x => EF.Functions.Like(x.Sku, like, "\\") || EF.Functions.Like(EF.Functions.Collate(x.ProductName.Replace("đ", "d").Replace("Đ", "D"), Paging.SearchCollation), nameLike, "\\"));
            }
            var total = await query.CountAsync(ct);
            var rows = await query.OrderBy(x => x.ProductName).ThenBy(x => x.Sku).Skip((p - 1) * size).Take(size).ToListAsync(ct);
            var items = rows.Select(x => new StockRow(x.Id, x.Sku, x.ProductName, x.Name,
                x.OnHand ?? 0, x.Reserved ?? 0, (x.OnHand ?? 0) - (x.Reserved ?? 0))).ToList();
            return new PageResult<StockRow>(items, p, size, total);
        }, ct);
    }

    public async Task<StockRow> AdjustAsync(Guid tenantId, Guid actor, AdjustStockRequest dto, CancellationToken ct)
    {
        if (dto.Delta == 0) throw new AppException(400, "Delta must not be zero");
        var warehouseId = dto.WarehouseId ?? await EnsureDefaultWarehouseAsync(tenantId, ct);

        // First receipt creates the row; two concurrent first receipts race on the unique index, so retry once.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await _db.InTenantAsync(tenantId, async ctx =>
                {
                    var v = await ctx.Variants.AsNoTracking().Where(x => x.Id == dto.VariantId)
                        .Select(x => new { x.Sku, x.Name, ProductName = x.Product!.Name }).FirstOrDefaultAsync(ct)
                        ?? throw new AppException(404, "Variant not found");

                    if (!await ctx.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsActive, ct)) throw new AppException(404, "Warehouse not found or inactive");
                    var exists = await ctx.InventoryLevels.AnyAsync(l => l.VariantId == dto.VariantId && l.WarehouseId == warehouseId, ct);
                    if (!exists)
                    {
                        if (dto.Delta < 0) throw new AppException(409, "Cannot remove stock that does not exist");
                        ctx.InventoryLevels.Add(new InventoryLevel { TenantId = tenantId, VariantId = dto.VariantId, WarehouseId = warehouseId });
                        await ctx.SaveChangesAsync(ct);
                    }
                    if (!await InventoryOps.TryAdjustAsync(ctx, tenantId, warehouseId, dto.VariantId, dto.Delta, actor, dto.Note, ct))
                        throw new AppException(409, "On-hand stock cannot drop below the quantity already reserved by open orders");
                    ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "inventory.adjusted", new { dto.VariantId, dto.Delta }));

                    var level = await ctx.InventoryLevels.AsNoTracking()
                        .FirstAsync(l => l.VariantId == dto.VariantId && l.WarehouseId == warehouseId, ct);
                    return new StockRow(dto.VariantId, v.Sku, v.ProductName, v.Name, level.OnHand, level.Reserved, level.OnHand - level.Reserved);
                }, ct);
            }
            catch (DbUpdateException e) when (attempt == 0 && SqlErrors.IsUniqueViolation(e)) { /* lost the race: retry */ }
        }
    }

    public Task<List<StockMovement>> MovementsAsync(Guid tenantId, Guid variantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, ctx => ctx.StockMovements.AsNoTracking().Where(m => m.VariantId == variantId)
            .OrderByDescending(m => m.CreatedAt).Take(100).ToListAsync(ct), ct);

    /// <summary>Creates the tenant's default warehouse on first use. Safe under races (unique filtered index).</summary>
    public async Task<Guid> EnsureDefaultWarehouseAsync(Guid tenantId, CancellationToken ct)
    {
        var id = await _db.InTenantAsync(tenantId, ctx => InventoryOps.DefaultWarehouseIdAsync(ctx, ct), ct);
        if (id is { } existing) return existing;
        try
        {
            return await _db.InTenantAsync(tenantId, ctx =>
            {
                var w = new Warehouse { TenantId = tenantId, Name = "Main warehouse", IsDefault = true };
                ctx.Warehouses.Add(w);
                return Task.FromResult(w.Id);
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            return await _db.InTenantAsync(tenantId, ctx => InventoryOps.DefaultWarehouseIdAsync(ctx, ct), ct)
                   ?? throw new InvalidOperationException("Default warehouse vanished");
        }
    }
}

[ApiController]
[Route("api/inventory")]
public sealed class InventoryController : ControllerBase
{
    private readonly InventoryService _svc;
    public InventoryController(InventoryService svc) => _svc = svc;

    [HttpGet, RequirePermissions("product.read")]
    public async Task<IActionResult> List([FromQuery] string? q, [FromQuery] Guid? warehouseId, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.ListAsync(User.RequireTenantId(), q, warehouseId, page, pageSize, ct));

    [HttpPost("adjust"), RequirePermissions("product.write")]
    public async Task<IActionResult> Adjust(AdjustStockRequest dto, CancellationToken ct) =>
        Ok(await _svc.AdjustAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpGet("{variantId:guid}/movements"), RequirePermissions("product.read")]
    public async Task<IActionResult> Movements(Guid variantId, CancellationToken ct) =>
        Ok(await _svc.MovementsAsync(User.RequireTenantId(), variantId, ct));
}
