using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Loyalty;
using Ecom.Api.Orders;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>Points and VIP tiers against a real SQL Server. Skipped unless ECOM_TEST_APP_CS is set.</summary>
public sealed class LoyaltyTests : IAsyncLifetime
{
    private sealed class NullMailer : IMailer
    {
        public Task SendAsync(string to, string subject, string body) => Task.CompletedTask;
    }

    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly CartService _cart;
    private readonly CheckoutService _checkout;
    private readonly OrdersService _orders;
    private readonly InventoryService _inventory;
    private readonly LoyaltyService _loyalty;

    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _actor = Guid.NewGuid();
    private Guid _variant;
    private Guid _user;

    public LoyaltyTests()
    {
        _cart = new CartService(_db);
        _checkout = new CheckoutService(_db, new NullMailer(), NullLogger<CheckoutService>.Instance);
        _orders = new OrdersService(_db);
        _inventory = new InventoryService(_db);
        _loyalty = new LoyaltyService(_db);
    }

    public async Task InitializeAsync()
    {
        _user = await _db.UnscopedAsync(ctx =>
        {
            var u = new User { Email = $"loyal-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.Customer };
            ctx.Users.Add(u);
            return Task.FromResult(u.Id);
        });
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = $"l{_tenant:N}"[..20], Name = "Loyalty test store", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        _variant = await _db.InTenantAsync(_tenant, ctx =>
        {
            var p = new Product { TenantId = _tenant, Name = "Shirt", Slug = "shirt", Status = ProductStatus.Active };
            var v = new Variant { TenantId = _tenant, Sku = "SKU-L1", Name = "M", PriceVnd = 100_000 };
            p.Variants.Add(v);
            ctx.Products.Add(p);
            ctx.CustomerAccounts.Add(new CustomerAccount { TenantId = _tenant, UserId = _user, FullName = "Loyal Customer" });
            return Task.FromResult(v.Id);
        });
        await _inventory.AdjustAsync(_tenant, _actor, new AdjustStockRequest { VariantId = _variant, Delta = 50 }, default);
    }

    public async Task DisposeAsync()
    {
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.PointsEntries.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.OrderItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Orders.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StockMovements.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CartItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.InventoryLevels.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Variants.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Products.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CustomerAccounts.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.VipTiers.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.LoyaltyConfigs.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Warehouses.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StoreSettings.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync();
            return true;
        });
        await _db.UnscopedAsync(async ctx =>
        {
            await ctx.Users.Where(u => u.Id == _user).ExecuteDeleteAsync();
            return true;
        });
    }

    private Task EnableAsync(bool on = true) =>
        _loyalty.SetConfigAsync(_tenant, _actor,
            new LoyaltyConfigRequest { IsEnabled = on, EarnVndPerPoint = 1000, PointValueVnd = 100, MaxRedeemPercent = 50 }, default);

    private Task<TierDto> SilverAsync() =>
        _loyalty.CreateTierAsync(_tenant, _actor,
            new TierRequest { Name = "Silver", MinSpendVnd = 100_000, DiscountPercent = 5, FreeShipping = false, PointsMultiplierPercent = 100 }, default);

    private async Task<OrderDto> PlaceAsync(long points = 0)
    {
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _variant, Quantity = 1 }, default);
        return await _checkout.PlaceAsync(_tenant, _user, new PlaceOrderRequest
        {
            ShipName = "Nguyen Van A", ShipPhone = "0901234567", ShipAddress = "1 Le Loi, District 1, HCMC",
            PaymentMethod = PaymentMethod.Cod, PointsToRedeem = points,
        }, default);
    }

    private Task FillCartAsync() =>
        _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _variant, Quantity = 1 }, default);

    private async Task DeliverAsync(Guid orderId)
    {
        foreach (var s in new[] { OrderStatus.Packed, OrderStatus.Shipped, OrderStatus.Delivered })
            await _orders.TransitionAsync(_tenant, _actor, orderId, s, default);
    }

    private Task<MyLoyaltyDto> MineAsync() => _loyalty.GetMineAsync(_tenant, _user, default);

    [IntegrationFact]
    public async Task Delivery_earns_points_and_reaches_the_tier()
    {
        await EnableAsync();
        await SilverAsync();
        var order = await PlaceAsync();               // 100,000 + 30,000 shipping
        Assert.Equal(130_000, order.TotalVnd);
        Assert.Equal(0, (await MineAsync()).PointsBalance); // nothing before delivery

        await DeliverAsync(order.Id);

        var me = await MineAsync();
        Assert.Equal(100, me.PointsBalance);          // 100,000 net / 1,000 (shipping does not earn)
        Assert.Equal(100_000, me.LifetimeSpendVnd);
        Assert.Equal("Silver", me.TierName);
        Assert.Equal(100, (await _orders.GetAsync(_tenant, order.Id, default)).PointsEarned);
    }

    [IntegrationFact]
    public async Task Next_order_gets_the_tier_discount_and_pays_with_points()
    {
        await EnableAsync();
        await SilverAsync();
        await DeliverAsync((await PlaceAsync()).Id);   // 100 points, Silver

        await FillCartAsync();
        var q = await _checkout.QuoteAsync(_tenant, _user, null, 1_000, default);
        Assert.Equal(5_000, q.TierDiscountVnd);
        Assert.Equal(100, q.MaxRedeemablePoints);      // limited by the balance, not by the 50% cap (475)
        Assert.Equal(100, q.PointsToRedeem);

        var order = await PlaceAsync(points: 100);
        // 100,000 - 5,000 (VIP) - 10,000 (100 points) + 30,000 shipping
        Assert.Equal(115_000, order.TotalVnd);
        Assert.Equal(100, order.PointsRedeemed);
        Assert.Equal(0, (await MineAsync()).PointsBalance);
    }

    [IntegrationFact]
    public async Task Asking_for_more_points_than_allowed_is_rejected()
    {
        await EnableAsync();
        var ex = await Assert.ThrowsAsync<AppException>(() => PlaceAsync(points: 10));
        Assert.Equal(400, ex.Status);
    }

    [IntegrationFact]
    public async Task Cancelling_gives_the_redeemed_points_back_exactly_once()
    {
        await EnableAsync();
        await SilverAsync();
        await DeliverAsync((await PlaceAsync()).Id);
        var order = await PlaceAsync(points: 100);
        Assert.Equal(0, (await MineAsync()).PointsBalance);

        await _orders.CancelMineAsync(_tenant, _user, order.Id, default);
        Assert.Equal(100, (await MineAsync()).PointsBalance);

        var again = await Assert.ThrowsAsync<AppException>(() => _orders.CancelMineAsync(_tenant, _user, order.Id, default));
        Assert.Equal(409, again.Status);
        Assert.Equal(100, (await MineAsync()).PointsBalance);
    }

    [IntegrationFact]
    public async Task Refund_after_delivery_takes_the_points_and_the_tier_back()
    {
        await EnableAsync();
        await SilverAsync();
        var order = await PlaceAsync();
        await DeliverAsync(order.Id);
        Assert.Equal("Silver", (await MineAsync()).TierName);

        await _db.InTenantAsync(_tenant, async ctx =>
        {
            await OrderWorkflow.TransitionAsync(ctx, _tenant, order.Id, OrderStatus.Refunded, _actor, default);
            return true;
        });

        var me = await MineAsync();
        Assert.Equal(0, me.PointsBalance);
        Assert.Equal(0, me.LifetimeSpendVnd);
        Assert.Null(me.TierName);
    }

    [IntegrationFact]
    public async Task Disabled_program_earns_nothing_and_gives_no_discount()
    {
        await SilverAsync(); // tier exists but the program is off
        var order = await PlaceAsync();
        await DeliverAsync(order.Id);
        var me = await MineAsync();
        Assert.False(me.ProgramEnabled);
        Assert.Equal(0, me.PointsBalance);
        await FillCartAsync();
        var q = await _checkout.QuoteAsync(_tenant, _user, null, 0, default);
        Assert.Equal(100_000, q.SubtotalVnd);
        Assert.Equal(0, q.TierDiscountVnd);
    }

    [IntegrationFact]
    public async Task Manual_adjustment_needs_a_balance_that_stays_non_negative()
    {
        await EnableAsync();
        var account = await _db.InTenantAsync(_tenant, ctx => ctx.CustomerAccounts.AsNoTracking().Select(a => a.Id).FirstAsync());
        Assert.Equal(50, await _loyalty.AdjustAsync(_tenant, _actor, account, new AdjustPointsRequest { Points = 50, Note = "Welcome gift" }, default));
        var ex = await Assert.ThrowsAsync<AppException>(() =>
            _loyalty.AdjustAsync(_tenant, _actor, account, new AdjustPointsRequest { Points = -60, Note = "Mistake" }, default));
        Assert.Equal(409, ex.Status);
        Assert.Equal(50, (await MineAsync()).PointsBalance);
    }
}
