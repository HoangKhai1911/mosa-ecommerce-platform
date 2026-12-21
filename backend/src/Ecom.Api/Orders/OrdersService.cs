using Ecom.Api.Common;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Orders;

public sealed class OrdersService
{
    // Statuses staff may set by hand. Paid and Refunded belong to the payment module (phase 2B).
    private static readonly HashSet<OrderStatus> StaffTargets = new()
        { OrderStatus.Packed, OrderStatus.Shipped, OrderStatus.Delivered, OrderStatus.Cancelled };

    private readonly ITenantDb _db;
    public OrdersService(ITenantDb db) => _db = db;

    // ---------------- customer ----------------

    public Task<PageResult<OrderRow>> ListMineAsync(Guid tenantId, Guid userId, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var q = ctx.Orders.AsNoTracking().Where(o => o.CustomerAccountId == account);
            var total = await q.CountAsync(ct);
            var items = await q.OrderByDescending(o => o.CreatedAt).Skip((p - 1) * size).Take(size)
                .Select(o => new OrderRow(o.Id, o.Number, o.Status, o.PaymentMethod, o.TotalVnd, o.ShipName, o.CreatedAt)).ToListAsync(ct);
            return new PageResult<OrderRow>(items, p, size, total);
        }, ct);
    }

    public Task<OrderDto> GetMineAsync(Guid tenantId, Guid userId, Guid orderId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var o = await ctx.Orders.AsNoTracking().Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == orderId && x.CustomerAccountId == account, ct)
                ?? throw new AppException(404, "Order not found"); // same answer for other people's orders
            return ToDto(o);
        }, ct);

    /// <summary>Customers may cancel only while nothing has been packed yet.</summary>
    public Task<OrderDto> CancelMineAsync(Guid tenantId, Guid userId, Guid orderId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var status = await ctx.Orders.Where(o => o.Id == orderId && o.CustomerAccountId == account)
                .Select(o => (OrderStatus?)o.Status).FirstOrDefaultAsync(ct) ?? throw new AppException(404, "Order not found");
            if (status != OrderStatus.Pending) throw new AppException(409, "Only orders that are still pending can be cancelled");
            await OrderWorkflow.TransitionAsync(ctx, tenantId, orderId, OrderStatus.Cancelled, userId, ct);
            return ToDto(await ctx.Orders.AsNoTracking().Include(x => x.Items).FirstAsync(x => x.Id == orderId, ct));
        }, ct);

    // ---------------- staff ----------------

    public Task<PageResult<OrderRow>> ListAsync(Guid tenantId, OrderStatus? status, string? q, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var query = ctx.Orders.AsNoTracking().Where(o => o.TenantId == tenantId);
            if (status is { } st) query = query.Where(o => o.Status == st);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Paging.LikeContains(q.Trim());
                var nameLike = Paging.FoldedLike(q);
                query = query.Where(o => EF.Functions.Like(o.Number, like, "\\") || EF.Functions.Like(EF.Functions.Collate(o.ShipName.Replace("đ", "d").Replace("Đ", "D"), Paging.SearchCollation), nameLike, "\\") || EF.Functions.Like(o.ShipPhone, like, "\\"));
            }
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(o => o.CreatedAt).Skip((p - 1) * size).Take(size)
                .Select(o => new OrderRow(o.Id, o.Number, o.Status, o.PaymentMethod, o.TotalVnd, o.ShipName, o.CreatedAt)).ToListAsync(ct);
            return new PageResult<OrderRow>(items, p, size, total);
        }, ct);
    }

    public Task<OrderDto> GetAsync(Guid tenantId, Guid orderId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx => ToDto(await ctx.Orders.AsNoTracking().Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == orderId, ct) ?? throw new AppException(404, "Order not found")), ct);

    public Task<OrderDto> TransitionAsync(Guid tenantId, Guid actor, Guid orderId, OrderStatus to, CancellationToken ct)
    {
        if (!StaffTargets.Contains(to)) throw new AppException(400, $"Staff cannot set status {to} manually");
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            await OrderWorkflow.TransitionAsync(ctx, tenantId, orderId, to, actor, ct);
            return ToDto(await ctx.Orders.AsNoTracking().Include(x => x.Items).FirstAsync(x => x.Id == orderId, ct));
        }, ct);
    }

    public static OrderDto ToDto(Order o) => new(
        o.Id, o.Number, o.Status, o.PaymentMethod, o.SubtotalVnd, o.DiscountVnd, o.ShippingFeeVnd, o.TotalVnd, o.CouponCode,
        o.ShipName, o.ShipPhone, o.ShipAddress, o.Note, o.ReservedUntil, o.CreatedAt,
        o.Items.Select(i => new OrderItemDto(i.VariantId, i.Sku, i.ProductName, i.VariantName, i.UnitPriceVnd, i.Quantity, i.LineTotalVnd)).ToList(),
        o.TierDiscountVnd, o.PointsRedeemed, o.PointsDiscountVnd, o.PointsEarned);
}
