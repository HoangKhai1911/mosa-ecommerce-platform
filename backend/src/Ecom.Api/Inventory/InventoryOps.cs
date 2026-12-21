using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Inventory;

/// <summary>
/// All stock mutations. Every change is ONE atomic UPDATE with its safety condition in the WHERE clause, so concurrent
/// requests cannot oversell: the row lock serialises them and the loser matches zero rows. The CHECK constraint
/// (0 &lt;= reserved &lt;= on_hand) is the last line of defence. Callers must lock variants in ascending id order to avoid deadlocks.
/// Phase 2 uses a single default warehouse per tenant.
/// </summary>
public static class InventoryOps
{
    public static Task<Guid?> DefaultWarehouseIdAsync(EcomDbContext ctx, CancellationToken ct) =>
        ctx.Warehouses.Where(w => w.IsDefault).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);

    public static async Task<bool> TryReserveAsync(
        EcomDbContext ctx, Guid tenantId, Guid warehouseId, Guid variantId, int qty, Guid orderId, CancellationToken ct)
    {
        var n = await ctx.InventoryLevels
            .Where(l => l.VariantId == variantId && l.WarehouseId == warehouseId && l.OnHand - l.Reserved >= qty)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Reserved, l => l.Reserved + qty), ct);
        if (n == 0) return false;
        Log(ctx, tenantId, warehouseId, variantId, StockMovementKind.Reserve, qty, orderId, null);
        return true;
    }

    public static async Task ReleaseAsync(
        EcomDbContext ctx, Guid tenantId, Guid warehouseId, Guid variantId, int qty, Guid orderId, CancellationToken ct)
    {
        var n = await ctx.InventoryLevels
            .Where(l => l.VariantId == variantId && l.WarehouseId == warehouseId && l.Reserved >= qty)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Reserved, l => l.Reserved - qty), ct);
        if (n == 0) throw new InvalidOperationException($"Inventory invariant violated: cannot release {qty} of variant {variantId}");
        Log(ctx, tenantId, warehouseId, variantId, StockMovementKind.Release, -qty, orderId, null);
    }

    /// <summary>Goods leave the warehouse: on-hand and reserved both drop.</summary>
    public static async Task ShipAsync(
        EcomDbContext ctx, Guid tenantId, Guid warehouseId, Guid variantId, int qty, Guid orderId, CancellationToken ct)
    {
        var n = await ctx.InventoryLevels
            .Where(l => l.VariantId == variantId && l.WarehouseId == warehouseId && l.Reserved >= qty)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.OnHand, l => l.OnHand - qty)
                .SetProperty(l => l.Reserved, l => l.Reserved - qty), ct);
        if (n == 0) throw new InvalidOperationException($"Inventory invariant violated: cannot ship {qty} of variant {variantId}");
        Log(ctx, tenantId, warehouseId, variantId, StockMovementKind.Ship, -qty, orderId, null);
    }

    /// <summary>Manual correction by staff. Refuses to drop on-hand below what is already reserved.</summary>
    public static async Task<bool> TryAdjustAsync(
        EcomDbContext ctx, Guid tenantId, Guid warehouseId, Guid variantId, int delta, Guid actor, string? note, CancellationToken ct)
    {
        var n = await ctx.InventoryLevels
            .Where(l => l.VariantId == variantId && l.WarehouseId == warehouseId && l.OnHand + delta >= l.Reserved)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.OnHand, l => l.OnHand + delta), ct);
        if (n == 0) return false;
        var m = Log(ctx, tenantId, warehouseId, variantId, StockMovementKind.Adjust, delta, null, note);
        m.ActorUserId = actor;
        return true;
    }

    /// <summary>Moves stock out of a warehouse for a transfer. Refuses to go below the reserved quantity.</summary>
    public static async Task<bool> TryTransferOutAsync(
        EcomDbContext ctx, Guid tenantId, Guid warehouseId, Guid variantId, int qty, Guid actor, string? note, CancellationToken ct)
    {
        var n = await ctx.InventoryLevels
            .Where(l => l.VariantId == variantId && l.WarehouseId == warehouseId && l.OnHand - qty >= l.Reserved)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.OnHand, l => l.OnHand - qty), ct);
        if (n == 0) return false;
        Log(ctx, tenantId, warehouseId, variantId, StockMovementKind.TransferOut, -qty, null, note).ActorUserId = actor;
        return true;
    }

    public static async Task TransferInAsync(
        EcomDbContext ctx, Guid tenantId, Guid warehouseId, Guid variantId, int qty, Guid actor, string? note, CancellationToken ct)
    {
        await ctx.InventoryLevels.Where(l => l.VariantId == variantId && l.WarehouseId == warehouseId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.OnHand, l => l.OnHand + qty), ct);
        Log(ctx, tenantId, warehouseId, variantId, StockMovementKind.TransferIn, qty, null, note).ActorUserId = actor;
    }

    private static StockMovement Log(EcomDbContext ctx, Guid tenantId, Guid warehouseId, Guid variantId,
        StockMovementKind kind, int qty, Guid? orderId, string? note)
    {
        var m = new StockMovement
        {
            TenantId = tenantId, WarehouseId = warehouseId, VariantId = variantId,
            Kind = kind, Quantity = qty, OrderId = orderId, Note = note,
        };
        ctx.StockMovements.Add(m);
        return m;
    }
}
