using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Orders;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>
/// End-to-end checks of the stock and order rules against a real SQL Server (skipped unless ECOM_TEST_APP_CS is set).
/// Each test class instance creates its own tenant, so tests can run in parallel and clean up after themselves.
/// </summary>
public sealed class CommerceTests : IAsyncLifetime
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

    private readonly Guid _tenant = Guid.NewGuid();
    private Guid _variant;
    private Guid _userA, _userB;

    public CommerceTests()
    {
        _cart = new CartService(_db);
        _checkout = new CheckoutService(_db, new NullMailer(), NullLogger<CheckoutService>.Instance);
        _orders = new OrdersService(_db);
        _inventory = new InventoryService(_db);
    }

    public async Task InitializeAsync()
    {
        _userA = await NewCustomerAsync("a");
        _userB = await NewCustomerAsync("b");
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = $"t{_tenant:N}"[..20], Name = "Test store", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        _variant = await _db.InTenantAsync(_tenant, ctx =>
        {
            var p = new Product { TenantId = _tenant, Name = "Shirt", Slug = "shirt", Status = ProductStatus.Active };
            var v = new Variant { TenantId = _tenant, Sku = "SKU-1", Name = "M", PriceVnd = 100_000 };
            p.Variants.Add(v);
            ctx.Products.Add(p);
            return Task.FromResult(v.Id);
        });
    }

    public async Task DisposeAsync()
    {
        // FK-safe order. Audit rows are append-only for the app login and are left behind on purpose.
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.OrderItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Orders.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StockMovements.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CartItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.InventoryLevels.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Variants.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Products.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Coupons.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CustomerAccounts.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Warehouses.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StoreSettings.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync();
            return true;
        });
        await _db.UnscopedAsync(async ctx =>
        {
            await ctx.Users.Where(u => u.Id == _userA || u.Id == _userB).ExecuteDeleteAsync();
            return true;
        });
    }

    private async Task<Guid> NewCustomerAsync(string tag)
    {
        var id = await _db.UnscopedAsync(ctx =>
        {
            var u = new User { Email = $"cust-{tag}-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.Customer };
            ctx.Users.Add(u);
            return Task.FromResult(u.Id);
        });
        return id;
    }

    private async Task GiveAccountAsync(Guid userId) =>
        await _db.InTenantAsync(_tenant, ctx =>
        {
            ctx.CustomerAccounts.Add(new CustomerAccount { TenantId = _tenant, UserId = userId, FullName = "Test" });
            return Task.FromResult(true);
        });

    private async Task StockAsync(int qty)
    {
        var actor = Guid.NewGuid();
        await _inventory.AdjustAsync(_tenant, actor, new AdjustStockRequest { VariantId = _variant, Delta = qty }, default);
    }

    private async Task<(int OnHand, int Reserved)> LevelAsync()
    {
        var l = await _db.InTenantAsync(_tenant, ctx => ctx.InventoryLevels.AsNoTracking().FirstAsync(x => x.VariantId == _variant));
        return (l.OnHand, l.Reserved);
    }

    private async Task PrepareCartAsync(Guid user, int qty)
    {
        if (!await _db.InTenantAsync(_tenant, ctx => ctx.CustomerAccounts.AnyAsync(c => c.UserId == user))) await GiveAccountAsync(user);
        await _cart.SetItemAsync(_tenant, user, new SetCartItemRequest { VariantId = _variant, Quantity = qty }, default);
    }

    private static PlaceOrderRequest Address() => new()
    {
        ShipName = "Nguyen Van A", ShipPhone = "0901234567", ShipAddress = "1 Le Loi, District 1, HCMC",
    };

    [IntegrationFact]
    public async Task Two_buyers_racing_for_the_last_unit_exactly_one_wins()
    {
        await StockAsync(1);
        await PrepareCartAsync(_userA, 1);
        await PrepareCartAsync(_userB, 1);

        var results = await Task.WhenAll(
            Attempt(_userA), Attempt(_userB));

        Assert.Single(results, r => r is null);                 // one order placed
        var loser = Assert.Single(results, r => r is not null); // one rejected
        Assert.Equal(409, loser!.Status);
        Assert.Equal((1, 1), await LevelAsync());               // never reserved more than on hand

        async Task<AppException?> Attempt(Guid u)
        {
            try { await _checkout.PlaceAsync(_tenant, u, Address(), default); return null; }
            catch (AppException e) { return e; }
        }
    }

    [IntegrationFact]
    public async Task Cancelling_releases_the_reserved_stock()
    {
        await StockAsync(5);
        await PrepareCartAsync(_userA, 2);
        var order = await _checkout.PlaceAsync(_tenant, _userA, Address(), default);
        Assert.Equal((5, 2), await LevelAsync());

        var cancelled = await _orders.CancelMineAsync(_tenant, _userA, order.Id, default);

        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal((5, 0), await LevelAsync());
        await Assert.ThrowsAsync<AppException>(() => _orders.CancelMineAsync(_tenant, _userA, order.Id, default)); // not twice
    }

    [IntegrationFact]
    public async Task Another_customer_cannot_see_or_cancel_my_order()
    {
        await StockAsync(5);
        await PrepareCartAsync(_userA, 1);
        await GiveAccountAsync(_userB);
        var order = await _checkout.PlaceAsync(_tenant, _userA, Address(), default);

        var e1 = await Assert.ThrowsAsync<AppException>(() => _orders.GetMineAsync(_tenant, _userB, order.Id, default));
        var e2 = await Assert.ThrowsAsync<AppException>(() => _orders.CancelMineAsync(_tenant, _userB, order.Id, default));
        Assert.Equal(404, e1.Status);
        Assert.Equal(404, e2.Status);
    }

    [IntegrationFact]
    public async Task Expired_reservations_are_released_by_the_sweeper()
    {
        await StockAsync(3);
        await PrepareCartAsync(_userA, 3);
        var order = await _checkout.PlaceAsync(_tenant, _userA, Address(), default);
        Assert.Equal((3, 3), await LevelAsync());

        await _db.InSystemAsync(async ctx =>
        {
            await ctx.Orders.Where(o => o.Id == order.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.ReservedUntil, DateTime.UtcNow.AddMinutes(-1)));
            return true;
        });

        var sweeper = new ReservationExpiryService(_db, NullLogger<ReservationExpiryService>.Instance);
        Assert.True(await sweeper.RunOnceAsync(default) >= 1);

        Assert.Equal(OrderStatus.Cancelled, (await _orders.GetAsync(_tenant, order.Id, default)).Status);
        Assert.Equal((3, 0), await LevelAsync());
    }

    [IntegrationFact]
    public async Task Shipping_consumes_stock_and_cannot_be_cancelled_afterwards()
    {
        await StockAsync(4);
        await PrepareCartAsync(_userA, 1);
        var order = await _checkout.PlaceAsync(_tenant, _userA, Address(), default);
        var staff = Guid.NewGuid();

        await _orders.TransitionAsync(_tenant, staff, order.Id, OrderStatus.Packed, default);
        await _orders.TransitionAsync(_tenant, staff, order.Id, OrderStatus.Shipped, default);

        Assert.Equal((3, 0), await LevelAsync());
        await Assert.ThrowsAsync<AppException>(() => _orders.TransitionAsync(_tenant, staff, order.Id, OrderStatus.Cancelled, default));
        await Assert.ThrowsAsync<AppException>(() => _orders.TransitionAsync(_tenant, staff, order.Id, OrderStatus.Paid, default)); // payments own this
    }

    [IntegrationFact]
    public async Task Coupon_usage_limit_holds_under_concurrency_and_cancel_frees_a_use()
    {
        await StockAsync(10);
        await _db.InTenantAsync(_tenant, ctx =>
        {
            ctx.Coupons.Add(new Coupon { TenantId = _tenant, Code = "ONCE", Kind = CouponKind.Fixed, Value = 10_000, UsageLimit = 1 });
            return Task.FromResult(true);
        });
        await PrepareCartAsync(_userA, 1);
        await PrepareCartAsync(_userB, 1);

        async Task<OrderDto?> Try(Guid u)
        {
            try { return await _checkout.PlaceAsync(_tenant, u, new PlaceOrderRequest
                { ShipName = "X Y", ShipPhone = "0901234567", ShipAddress = "somewhere 12345", CouponCode = "once" }, default); }
            catch (AppException) { return null; }
        }
        var results = await Task.WhenAll(Try(_userA), Try(_userB));
        var winner = Assert.Single(results, r => r is not null)!;
        Assert.Equal(10_000, winner.DiscountVnd);

        var owner = results[0] is not null ? _userA : _userB;
        await _orders.CancelMineAsync(_tenant, owner, winner.Id, default);
        var used = await _db.InTenantAsync(_tenant, ctx => ctx.Coupons.Where(c => c.Code == "ONCE").Select(c => c.UsedCount).FirstAsync());
        Assert.Equal(0, used);
    }

    [IntegrationFact]
    public async Task Staff_cannot_remove_stock_that_is_already_reserved()
    {
        await StockAsync(2);
        await PrepareCartAsync(_userA, 2);
        await _checkout.PlaceAsync(_tenant, _userA, Address(), default);

        var e = await Assert.ThrowsAsync<AppException>(() => _inventory.AdjustAsync(_tenant, Guid.NewGuid(),
            new AdjustStockRequest { VariantId = _variant, Delta = -1 }, default));
        Assert.Equal(409, e.Status);
    }

    [IntegrationFact]
    public async Task A_sold_out_variant_cannot_be_added_to_the_cart()
    {
        await GiveAccountAsync(_userA);
        var e = await Assert.ThrowsAsync<AppException>(() =>
            _cart.SetItemAsync(_tenant, _userA, new SetCartItemRequest { VariantId = _variant, Quantity = 1 }, default));
        Assert.Equal(409, e.Status);
        Assert.Equal("This item is sold out.", e.Message);
        Assert.Empty((await _cart.GetAsync(_tenant, _userA, default)).Lines);
    }

    [IntegrationFact]
    public async Task Add_to_cart_accumulates_and_stops_at_the_available_stock()
    {
        await StockAsync(5);
        await GiveAccountAsync(_userA);
        await _cart.SetItemAsync(_tenant, _userA, new SetCartItemRequest { VariantId = _variant, Quantity = 2, Add = true }, default);
        var cart = await _cart.SetItemAsync(_tenant, _userA, new SetCartItemRequest { VariantId = _variant, Quantity = 2, Add = true }, default);
        Assert.Equal(4, Assert.Single(cart.Lines).Quantity);

        var e = await Assert.ThrowsAsync<AppException>(() =>
            _cart.SetItemAsync(_tenant, _userA, new SetCartItemRequest { VariantId = _variant, Quantity = 2, Add = true }, default));
        Assert.Equal(409, e.Status);
        Assert.Contains("Only 5 left", e.Message);
        Assert.Equal(4, Assert.Single((await _cart.GetAsync(_tenant, _userA, default)).Lines).Quantity);
    }

    [IntegrationFact]
    public async Task Setting_a_line_above_the_stock_is_rejected_but_lowering_it_is_always_allowed()
    {
        await StockAsync(3);
        await PrepareCartAsync(_userA, 3);
        var e = await Assert.ThrowsAsync<AppException>(() =>
            _cart.SetItemAsync(_tenant, _userA, new SetCartItemRequest { VariantId = _variant, Quantity = 4 }, default));
        Assert.Equal(409, e.Status);

        // Someone else buys the shelf empty meanwhile; the first customer can still reduce or remove the line.
        await _inventory.AdjustAsync(_tenant, Guid.NewGuid(), new AdjustStockRequest { VariantId = _variant, Delta = -3 }, default);
        var lowered = await _cart.SetItemAsync(_tenant, _userA, new SetCartItemRequest { VariantId = _variant, Quantity = 1 }, default);
        Assert.Equal(1, Assert.Single(lowered.Lines).Quantity);
        var removed = await _cart.SetItemAsync(_tenant, _userA, new SetCartItemRequest { VariantId = _variant, Quantity = 0 }, default);
        Assert.Empty(removed.Lines);
    }

    [IntegrationFact]
    public async Task Order_search_ignores_accents_and_case_in_the_customer_name()
    {
        await StockAsync(5);
        await PrepareCartAsync(_userA, 1);
        await _checkout.PlaceAsync(_tenant, _userA, new PlaceOrderRequest
        {
            ShipName = "Đặng Thị Hương", ShipPhone = "0901234567", ShipAddress = "1 Le Loi, District 1, HCMC",
        }, default);

        foreach (var term in new[] { "dang thi huong", "ĐẶNG", "huong", "Hương", "thi h" })
        {
            var hits = await _orders.ListAsync(_tenant, null, term, 1, 20, default);
            Assert.Single(hits.Items);
        }
        Assert.Empty((await _orders.ListAsync(_tenant, null, "nguyen", 1, 20, default)).Items);
    }
}
