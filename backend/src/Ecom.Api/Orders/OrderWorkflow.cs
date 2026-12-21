using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Loyalty;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Orders;

/// <summary>
/// The single place where an order changes status. Shared by staff, customers and the expiry job so the stock and
/// coupon side effects can never diverge. Must run inside ITenantDb.InTenantAsync for the order's tenant.
/// </summary>
public static class OrderWorkflow
{
    public static async Task TransitionAsync(
        EcomDbContext ctx, Guid tenantId, Guid orderId, OrderStatus to, Guid? actorUserId, CancellationToken ct)
    {
        var order = await ctx.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.Status, o.PaymentMethod, o.CouponId })
            .FirstOrDefaultAsync(ct) ?? throw new AppException(404, "Order not found");

        if (!OrderStateMachine.CanTransition(order.Status, to, order.PaymentMethod))
            throw new AppException(409, $"An order that is {order.Status} cannot become {to}");

        // Atomic claim: only one concurrent caller can move the order out of `from`; the others get a conflict.
        var now = DateTime.UtcNow;
        var claimed = await ctx.Orders
            .Where(o => o.Id == orderId && o.Status == order.Status)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Status, to)
                .SetProperty(o => o.ReservedUntil, (DateTime?)null)
                .SetProperty(o => o.UpdatedAt, now), ct);
        if (claimed == 0) throw new AppException(409, "The order was changed by someone else; reload and retry");

        var holdsBefore = OrderStateMachine.HoldsReservation(order.Status);
        if (holdsBefore && (to is OrderStatus.Cancelled or OrderStatus.Shipped or OrderStatus.Refunded))
        {
            var items = await ctx.OrderItems.Where(i => i.OrderId == orderId)
                .OrderBy(i => i.VariantId).Select(i => new { i.VariantId, i.Quantity }).ToListAsync(ct);
            var wh = await InventoryOps.DefaultWarehouseIdAsync(ctx, ct)
                     ?? throw new InvalidOperationException("Default warehouse missing for an order that holds stock");
            foreach (var i in items)
            {
                if (to == OrderStatus.Shipped) await InventoryOps.ShipAsync(ctx, tenantId, wh, i.VariantId, i.Quantity, orderId, ct);
                else await InventoryOps.ReleaseAsync(ctx, tenantId, wh, i.VariantId, i.Quantity, orderId, ct);
            }
        }

        // A cancelled order frees its coupon use again.
        if (to == OrderStatus.Cancelled && order.CouponId is { } couponId)
            await ctx.Coupons.Where(c => c.Id == couponId && c.UsedCount > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedCount, c => c.UsedCount - 1), ct);

        // Points: earn on delivery, give redeemed points back on cancel/refund, reverse earnings on a refund after delivery.
        await LoyaltyOps.OnOrderTransitionAsync(ctx, tenantId, orderId, order.Status, to, ct);

        ctx.AuditLogs.Add(AuditLog.Create(tenantId, actorUserId, "order.status",
            new { orderId, from = order.Status.ToString(), to = to.ToString() }));
    }
}
