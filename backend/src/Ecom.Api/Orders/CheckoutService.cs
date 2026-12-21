using System.Text;
using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Loyalty;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Orders;

public sealed class CheckoutService
{
    private readonly ITenantDb _db;
    private readonly IMailer _mailer;
    private readonly ILogger<CheckoutService> _log;

    public CheckoutService(ITenantDb db, IMailer mailer, ILogger<CheckoutService> log)
    {
        _db = db;
        _mailer = mailer;
        _log = log;
    }

    public Task<QuoteView> QuoteAsync(Guid tenantId, Guid userId, string? couponCode, long pointsToRedeem, CancellationToken ct) =>
        QuoteCoreAsync(tenantId, userId, null, couponCode, pointsToRedeem, ct);

    /// <summary>The price of an explicit list of lines (the assistant's draft order) with the customer's VIP perks; no coupon, no points, the cart is not touched.</summary>
    public Task<QuoteView> QuoteLinesAsync(Guid tenantId, Guid userId, IReadOnlyList<(Guid VariantId, int Quantity)> lines, CancellationToken ct) =>
        QuoteCoreAsync(tenantId, userId, lines, null, 0, ct);

    private Task<QuoteView> QuoteCoreAsync(Guid tenantId, Guid userId, IReadOnlyList<(Guid VariantId, int Quantity)>? explicitLines, string? couponCode, long pointsToRedeem, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var lines = explicitLines is null
                ? await CartService.LoadLinesAsync(ctx, account, ct)
                : await CartService.LinesForAsync(ctx, explicitLines, ct);
            var settings = await GetSettingsAsync(ctx, ct);
            var subtotal = lines.Sum(l => l.LineTotalVnd);

            string? problem = null;
            CouponRule? rule = null;
            var code = NormalizeCode(couponCode);
            if (code is not null)
            {
                var coupon = await ctx.Coupons.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, ct);
                if (coupon is null) problem = "Coupon not found";
                else
                {
                    var rejection = PricingCalculator.Check(coupon.ToRule(), subtotal, DateTime.UtcNow);
                    if (rejection == CouponRejection.None) rule = coupon.ToRule(); else problem = rejection.ToString();
                }
            }
            var loyalty = await LoadLoyaltyAsync(ctx, account, ct);
            var price = LoyaltyRules.Calculate(subtotal, rule, loyalty.Tier, loyalty.Config, pointsToRedeem, loyalty.Balance,
                settings.ShippingFlatFeeVnd, settings.FreeShippingThresholdVnd);
            var canCheckout = lines.Count > 0 && lines.All(l => l.Purchasable && l.Available >= l.Quantity) && problem is null;
            return new QuoteView(lines, price.SubtotalVnd, price.CouponDiscountVnd, price.ShippingFeeVnd, price.TotalVnd,
                rule is null ? null : code, problem, canCheckout,
                price.TierDiscountVnd, loyalty.Tier?.Name, price.PointsRedeemed, price.PointsDiscountVnd, price.MaxRedeemablePoints, loyalty.Balance);
        }, ct);

    /// <summary>
    /// Everything happens in ONE transaction: coupon claim, stock reservation, order rows, cart clearing (cart orders only).
    /// Any failure (for example the last unit was just taken) throws and rolls everything back.
    /// </summary>
    public Task<OrderDto> PlaceAsync(Guid tenantId, Guid userId, PlaceOrderRequest dto, CancellationToken ct) =>
        PlaceCoreAsync(tenantId, userId, null, dto, null, ct);

    /// <summary>
    /// Places an order for an explicit list of lines instead of the cart (used by the assistant after the customer confirmed a draft).
    /// Same transaction, stock reservation, pricing and audit as <see cref="PlaceAsync"/>; the customer's cart is left as it was.
    /// </summary>
    public Task<OrderDto> PlaceLinesAsync(Guid tenantId, Guid userId, IReadOnlyList<(Guid VariantId, int Quantity)> lines, PlaceOrderRequest dto, string via, CancellationToken ct) =>
        PlaceCoreAsync(tenantId, userId, lines, dto, via, ct);

    private async Task<OrderDto> PlaceCoreAsync(Guid tenantId, Guid userId, IReadOnlyList<(Guid VariantId, int Quantity)>? explicitLines, PlaceOrderRequest dto, string? via, CancellationToken ct)
    {
        var order = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            // Ordered by variant id: consistent lock order.
            var lines = explicitLines is null
                ? await CartService.LoadLinesAsync(ctx, account, ct)
                : await CartService.LinesForAsync(ctx, explicitLines, ct);
            if (lines.Count == 0) throw new AppException(400, explicitLines is null ? "Your cart is empty" : "The order has no items");
            var bad = lines.FirstOrDefault(l => !l.Purchasable);
            if (bad is not null) throw new AppException(409, $"\"{bad.ProductName}\" is no longer available");

            var settings = await GetSettingsAsync(ctx, ct);
            var subtotal = lines.Sum(l => l.LineTotalVnd);
            var now = DateTime.UtcNow;
            if (dto.PaymentMethod == PaymentMethod.Online && !await ctx.PaymentGatewayConfigs.AnyAsync(c => c.IsActive, ct))
                throw new AppException(400, "Online payment is not available in this store; choose cash on delivery");

            CouponRule? rule = null;
            Coupon? coupon = null;
            var code = NormalizeCode(dto.CouponCode);
            if (code is not null)
            {
                coupon = await ctx.Coupons.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, ct)
                         ?? throw new AppException(400, "Coupon not found");
                var rejection = PricingCalculator.Check(coupon.ToRule(), subtotal, now);
                if (rejection != CouponRejection.None) throw new AppException(400, $"Coupon cannot be used: {rejection}");
                rule = coupon.ToRule();

                // Atomic claim: the usage limit is re-checked inside the UPDATE, so concurrent orders cannot exceed it.
                var claimed = await ctx.Coupons
                    .Where(c => c.Id == coupon.Id && c.IsActive && (c.UsageLimit == null || c.UsedCount < c.UsageLimit))
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedCount, c => c.UsedCount + 1), ct);
                if (claimed == 0) throw new AppException(409, "Coupon usage limit reached");
            }

            var loyalty = await LoadLoyaltyAsync(ctx, account, ct);
            var price = LoyaltyRules.Calculate(subtotal, rule, loyalty.Tier, loyalty.Config, dto.PointsToRedeem, loyalty.Balance,
                settings.ShippingFlatFeeVnd, settings.FreeShippingThresholdVnd);
            if (dto.PointsToRedeem > price.PointsRedeemed)
                throw new AppException(400, $"You can redeem at most {price.MaxRedeemablePoints} points on this order");

            var order = new Order
            {
                TenantId = tenantId, Number = OrderNumber.Generate(now), CustomerAccountId = account,
                PaymentMethod = dto.PaymentMethod, Status = OrderStatus.Pending,
                SubtotalVnd = price.SubtotalVnd, DiscountVnd = price.CouponDiscountVnd, ShippingFeeVnd = price.ShippingFeeVnd, TotalVnd = price.TotalVnd,
                TierDiscountVnd = price.TierDiscountVnd, PointsRedeemed = price.PointsRedeemed, PointsDiscountVnd = price.PointsDiscountVnd,
                CouponId = coupon?.Id, CouponCode = rule is null ? null : code,
                ShipName = dto.ShipName.Trim(), ShipPhone = dto.ShipPhone, ShipAddress = dto.ShipAddress.Trim(), Note = dto.Note,
                // Online orders must be paid quickly (stock is held only briefly); COD orders wait for staff confirmation.
                ReservedUntil = dto.PaymentMethod == PaymentMethod.Online ? now.AddMinutes(settings.ReservationMinutes) : now.AddHours(settings.CodHoldHours),
                CreatedAt = now, UpdatedAt = now,
            };

            var wh = await InventoryOps.DefaultWarehouseIdAsync(ctx, ct);
            foreach (var l in lines)
            {
                if (wh is null || !await InventoryOps.TryReserveAsync(ctx, tenantId, wh.Value, l.VariantId, l.Quantity, order.Id, ct))
                    throw new AppException(409, $"Not enough stock for \"{l.ProductName} - {l.VariantName}\"");
                order.Items.Add(new OrderItem
                {
                    TenantId = tenantId, VariantId = l.VariantId, ProductName = l.ProductName, VariantName = l.VariantName,
                    Sku = l.Sku, UnitPriceVnd = l.UnitPriceVnd, Quantity = l.Quantity, LineTotalVnd = l.LineTotalVnd,
                });
            }

            if (price.PointsRedeemed > 0)
            {
                // Atomic: the balance is re-checked inside the UPDATE, so two parallel orders cannot spend the same points.
                var spent = price.PointsRedeemed;
                var taken = await ctx.CustomerAccounts.Where(a => a.Id == account && a.PointsBalance >= spent)
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.PointsBalance, a => a.PointsBalance - spent), ct);
                if (taken == 0) throw new AppException(409, "Not enough loyalty points");
                ctx.PointsEntries.Add(new PointsEntry
                {
                    TenantId = tenantId, CustomerAccountId = account, Kind = PointsEntryKind.Redeem,
                    Points = -spent, OrderId = order.Id, CreatedAt = now,
                });
            }

            ctx.Orders.Add(order);
            if (explicitLines is null) await ctx.CartItems.Where(c => c.CustomerAccountId == account).ExecuteDeleteAsync(ct);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, userId, "order.placed", new { order.Id, order.Number, order.TotalVnd, via }));
            return OrdersService.ToDto(order);
        }, ct);

        await SendConfirmationAsync(userId, order);
        return order;
    }

    /// <summary>Mail problems must never undo an order that is already committed.</summary>
    private async Task SendConfirmationAsync(Guid userId, OrderDto o)
    {
        try
        {
            var email = await _db.UnscopedAsync(ctx => ctx.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(), default);
            if (email is null) return;
            var sb = new StringBuilder()
                .AppendLine($"Thank you! Your order {o.Number} has been received.")
                .AppendLine();
            foreach (var i in o.Items) sb.AppendLine($"- {i.ProductName} ({i.VariantName}) x{i.Quantity}: {i.LineTotalVnd:N0} VND");
            sb.AppendLine().AppendLine($"Discount: {o.DiscountVnd:N0} VND");
            if (o.TierDiscountVnd > 0) sb.AppendLine($"VIP discount: {o.TierDiscountVnd:N0} VND");
            if (o.PointsDiscountVnd > 0) sb.AppendLine($"Paid with {o.PointsRedeemed:N0} points: {o.PointsDiscountVnd:N0} VND");
            sb
              .AppendLine($"Shipping: {o.ShippingFeeVnd:N0} VND")
              .AppendLine(o.PaymentMethod == PaymentMethod.Cod
                  ? $"Total to pay on delivery: {o.TotalVnd:N0} VND"
                  : $"Total: {o.TotalVnd:N0} VND. Please complete the online payment before the stock reservation ends.");
            await _mailer.SendAsync(email, $"Order {o.Number} confirmation", sb.ToString());
        }
        catch (Exception e) { _log.LogWarning(e, "Order confirmation email failed for {Order}", o.Number); }
    }

    private sealed record LoyaltyContext(LoyaltyConfig? Config, TierRule? Tier, long Balance);

    private static async Task<LoyaltyContext> LoadLoyaltyAsync(EcomDbContext ctx, Guid accountId, CancellationToken ct)
    {
        var cfg = await LoyaltyOps.LoadConfigAsync(ctx, ct);
        var balance = await ctx.CustomerAccounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.PointsBalance).FirstAsync(ct);
        // A disabled program grants neither VIP perks nor point redemption.
        if (cfg is not { IsEnabled: true }) return new LoyaltyContext(null, null, 0);
        return new LoyaltyContext(cfg, await LoyaltyOps.CurrentTierAsync(ctx, accountId, cfg, ct), balance);
    }

    public static string? NormalizeCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    public static async Task<StoreSettings> GetSettingsAsync(EcomDbContext ctx, CancellationToken ct) =>
        await ctx.StoreSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new StoreSettings();
}
