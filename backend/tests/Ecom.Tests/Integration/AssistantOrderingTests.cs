using System.Text.Json;
using System.Text.Json.Nodes;
using Ecom.Api.Ai;
using Ecom.Api.Care;
using Ecom.Api.Common;
using Ecom.Api.Delivery;
using Ecom.Api.Inventory;
using Ecom.Api.Loyalty;
using Ecom.Api.Orders;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>
/// The assistant's ordering, delivery and complaint tools against a real database, driven directly (no model), the way ChatService drives them:
/// a turn = one customer message, the tool calls the model makes for it, then the server's closing note and MarkShown.
/// Skipped unless ECOM_TEST_APP_CS is set.
/// </summary>
public sealed class AssistantOrderingTests : IAsyncLifetime
{
    private sealed class NullMailer : IMailer
    {
        public Task SendAsync(string to, string subject, string body) => Task.CompletedTask;
    }

    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly string _slug;
    private readonly Guid _conversation = Guid.NewGuid();
    private readonly InventoryService _inventory;
    private readonly CartService _cart;
    private Guid _user, _other;
    private Guid _blackM, _blackL, _whiteL;
    private const string Slug = "ao-thun";
    private const string Address = "12 Le Loi, Quan 1, Ho Chi Minh";

    public AssistantOrderingTests()
    {
        _slug = $"a{_tenant:N}"[..20];
        _inventory = new InventoryService(_db);
        _cart = new CartService(_db);
    }

    private AssistantTools Tools(AiOptions? options = null)
    {
        var stores = new StoreResolver(_db);
        return new AssistantTools(new StorefrontService(_db, stores), new OrdersService(_db), new LoyaltyService(_db),
            new CheckoutService(_db, new NullMailer(), NullLogger<CheckoutService>.Instance), new DeliveryService(_db), new ComplaintsService(_db),
            _drafts, Options.Create(options ?? new AiOptions()), _db);
    }

    private readonly DraftOrderStore _drafts = new();

    public async Task InitializeAsync()
    {
        _user = await NewUserAsync("a");
        _other = await NewUserAsync("b");
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = _slug, Name = "Assistant ordering test", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        (_blackM, _blackL, _whiteL) = await _db.InTenantAsync(_tenant, ctx =>
        {
            var p = new Product { TenantId = _tenant, Name = "Áo thun", Slug = Slug, Status = ProductStatus.Active };
            var a = new Variant { TenantId = _tenant, Sku = "AO-DEN-M", Name = "Đen / M", PriceVnd = 150_000 };
            var b = new Variant { TenantId = _tenant, Sku = "AO-DEN-L", Name = "Đen / L", PriceVnd = 150_000 };
            var c = new Variant { TenantId = _tenant, Sku = "AO-TRANG-L", Name = "Trắng / L", PriceVnd = 160_000 };
            p.Variants.Add(a); p.Variants.Add(b); p.Variants.Add(c);
            ctx.Products.Add(p);
            ctx.CustomerAccounts.Add(new CustomerAccount { TenantId = _tenant, UserId = _user, FullName = "Nguyen An", Phone = "0901234567" });
            ctx.CustomerAccounts.Add(new CustomerAccount { TenantId = _tenant, UserId = _other, FullName = "Tran Binh", Phone = "0907654321" });
            return Task.FromResult((a.Id, b.Id, c.Id));
        });
        var actor = Guid.NewGuid();
        await _inventory.AdjustAsync(_tenant, actor, new AdjustStockRequest { VariantId = _blackM, Delta = 5 }, default);
        await _inventory.AdjustAsync(_tenant, actor, new AdjustStockRequest { VariantId = _blackL, Delta = 5 }, default);
    }

    public async Task DisposeAsync()
    {
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.Complaints.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.DeliveryZones.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.OrderItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Orders.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StockMovements.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CartItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.InventoryLevels.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Variants.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Products.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CustomerAccounts.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Warehouses.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StoreSettings.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync();
            return true;
        });
        await _db.UnscopedAsync(async ctx => { await ctx.Users.Where(u => u.Id == _user || u.Id == _other).ExecuteDeleteAsync(); return true; });
    }

    private async Task<Guid> NewUserAsync(string tag) =>
        await _db.UnscopedAsync(ctx =>
        {
            var u = new User { Email = $"assist-{tag}-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.Customer };
            ctx.Users.Add(u);
            return Task.FromResult(u.Id);
        });

    private ToolContext Turn(int number, string message, Guid? user = null, bool guest = false) => new()
    {
        StoreSlug = _slug, TenantId = _tenant, CustomerUserId = guest ? null : user ?? _user,
        ConversationId = _conversation, TurnNumber = number, CustomerMessage = message,
    };

    private static async Task<JsonObject> Call(AssistantTools tools, ToolContext ctx, string tool, object? input = null)
    {
        var node = JsonSerializer.SerializeToNode(input ?? new { })!.AsObject();
        return JsonNode.Parse(await tools.ExecuteAsync(tool, node, ctx, default))!.AsObject();
    }

    /// <summary>What ChatService does at the end of a turn: build the closing note, then (after the reply is stored) mark the summary as shown.</summary>
    private static async Task<string?> EndTurn(AssistantTools tools, ToolContext ctx, string reply = "")
    {
        var note = await tools.ClosingNoteAsync(ctx, reply, default);
        if (note is not null) tools.MarkShown(ctx);
        return note;
    }

    private async Task ConfigureDeliveryAsync()
    {
        var delivery = new DeliveryService(_db);
        var staff = Guid.NewGuid();
        await delivery.SaveSettingsAsync(_tenant, staff, new DeliverySettingsRequest { CutoffHour = 17, Window = "Giao 8h-20h" }, default);
        await delivery.CreateZoneAsync(_tenant, staff, new DeliveryZoneRequest { Name = "Nội thành TP.HCM", Keywords = "Ho Chi Minh, HCM", MinDays = 1, MaxDays = 2, SortOrder = 1 }, default);
        await delivery.CreateZoneAsync(_tenant, staff, new DeliveryZoneRequest { Name = "Hà Nội", Keywords = "Ha Noi", MinDays = 2, MaxDays = 4, SortOrder = 2 }, default);
    }

    private async Task<(int OnHand, int Reserved)> LevelAsync(Guid variant)
    {
        var l = await _db.InTenantAsync(_tenant, ctx => ctx.InventoryLevels.AsNoTracking().FirstAsync(x => x.VariantId == variant));
        return (l.OnHand, l.Reserved);
    }

    private async Task<string> BuildConfirmedDraftAsync(AssistantTools tools, int qty = 2)
    {
        var t1 = Turn(1, "Mình muốn mua áo thun đen M");
        Assert.True((await Call(tools, t1, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = qty }))["ok"]!.GetValue<bool>());
        Assert.True((await Call(tools, t1, "draft_order_set_delivery", new { ship_name = "Nguyen An", ship_phone = "0901 234 567", ship_address = Address }))["ok"]!.GetValue<bool>());
        return (await EndTurn(tools, t1))!;
    }

    // ---------------- ordering ----------------

    [IntegrationFact]
    public async Task An_order_is_placed_only_after_the_customer_confirms_the_summary_they_were_shown()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools();
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _blackL, Quantity = 1 }, default);   // the website cart must stay untouched

        var summary = await BuildConfirmedDraftAsync(tools);
        Assert.Contains("x2: 300.000đ", summary);
        Assert.Contains("Giao tới: Nguyen An, 0901234567, " + Address, summary);     // the phone was cleaned
        Assert.Contains("Dự kiến giao:", summary);
        Assert.EndsWith("để mình đặt đơn này nhé.", summary);

        // Turn 2: the customer answers with a change request: the model must not be able to place the order.
        var t2 = Turn(2, "ok nhưng đổi sang size L");
        var refused = await Call(tools, t2, "place_order");
        Assert.Contains("not a clear confirmation", refused["error"]!.GetValue<string>());
        Assert.Equal(0, await _db.InTenantAsync(_tenant, ctx => ctx.Orders.CountAsync()));

        // Turn 3: the model tries to place the order in the very same turn in which it changed the draft.
        var t3 = Turn(2, "xác nhận");
        await Call(tools, t3, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 3 });
        var sameTurn = await Call(tools, t3, "place_order");
        Assert.Contains("has not confirmed this exact summary", sameTurn["error"]!.GetValue<string>());

        // The customer is shown the new summary and confirms it in the next message.
        var again = await EndTurn(tools, t3);
        Assert.Contains("x3: 450.000đ", again);
        var t4 = Turn(3, "Xác nhận");
        var ok = await Call(tools, t4, "place_order");
        Assert.True(ok["ok"]!.GetValue<bool>(), ok.ToJsonString());
        var number = ok["orderNumber"]!.GetValue<string>();

        var closing = await EndTurn(tools, t4);
        Assert.Contains(number, closing);
        Assert.Contains("Tổng thanh toán khi nhận hàng", closing);

        var order = await _db.InTenantAsync(_tenant, ctx => ctx.Orders.AsNoTracking().Include(o => o.Items).SingleAsync());
        Assert.Equal(number, order.Number);
        Assert.Equal(PaymentMethod.Cod, order.PaymentMethod);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.StartsWith("Đặt qua trợ lý AI", order.Note);
        Assert.Equal("0901234567", order.ShipPhone);
        Assert.Equal(450_000, order.SubtotalVnd);
        var item = Assert.Single(order.Items);
        Assert.Equal(3, item.Quantity);
        Assert.Equal(150_000, item.UnitPriceVnd);          // the price comes from the catalogue

        var level = await LevelAsync(_blackM);
        Assert.Equal(3, level.Reserved);                    // stock is reserved like for any other order
        var cart = await _cart.GetAsync(_tenant, _user, default);
        Assert.Single(cart.Lines);                           // and the customer's website cart is still there

        // The draft is gone, so the same confirmation cannot place a second order.
        var twice = await Call(tools, Turn(4, "ok"), "place_order");
        Assert.Contains("no draft order", twice["error"]!.GetValue<string>());
    }

    [IntegrationFact]
    public async Task A_question_between_the_summary_and_the_confirmation_forces_a_fresh_summary()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools();
        await BuildConfirmedDraftAsync(tools);              // summary shown in turn 1

        // Turn 2: the customer asks about something else; the assistant answers without touching the draft.
        await EndTurn(tools, Turn(2, "phí ship bao nhiêu vậy?"), "Phí ship là 30.000đ.");

        // The system prompt of turn 2 tells the model the summary was shown; turn 3 (after the unrelated question) tells it was not.
        Assert.Contains("displayed its summary under your previous reply", await tools.DraftContextAsync(Turn(2, "x"), default));
        Assert.Contains("has NOT been shown", await tools.DraftContextAsync(Turn(3, "ok"), default));
        Assert.Null(await tools.DraftContextAsync(Turn(2, "x", _other), default));       // nobody else's draft

        // Turn 3: a bare "ok" may be a reply to the shipping answer, not to the order: it is refused.
        var refused = await Call(tools, Turn(3, "ok"), "place_order");
        Assert.Contains("has not confirmed this exact summary", refused["error"]!.GetValue<string>());

        // The assistant shows the summary again; now an "ok" in the next message counts.
        var t3 = Turn(3, "ok");
        await Call(tools, t3, "draft_order_show");
        // If the model copied the summary into its own text, the server drops the model's copy; a plain sentence is kept.
        await tools.ClosingNoteAsync(t3, "Đơn hàng nháp: áo x2, tổng cộng 330.000đ", default);
        Assert.True(t3.ReplyRepeatsNote);
        await tools.ClosingNoteAsync(t3, "Mình hiển thị lại đơn cho bạn nhé.", default);
        Assert.False(t3.ReplyRepeatsNote);
        Assert.NotNull(await EndTurn(tools, t3));
        var placed = await Call(tools, Turn(4, "ok"), "place_order");
        Assert.True(placed["ok"]!.GetValue<bool>(), placed.ToJsonString());
    }

    [IntegrationFact]
    public async Task A_summary_that_was_never_displayed_cannot_be_confirmed()
    {
        var tools = Tools();
        var t1 = Turn(1, "mua áo đen M");
        await Call(tools, t1, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 1 });
        await Call(tools, t1, "draft_order_set_delivery", new { ship_name = "Nguyen An", ship_phone = "0901234567", ship_address = Address });
        await tools.ClosingNoteAsync(t1, "", default);       // built, but the reply was never stored: MarkShown is not called

        var refused = await Call(tools, Turn(2, "xác nhận"), "place_order");
        Assert.Contains("has not confirmed this exact summary", refused["error"]!.GetValue<string>());
    }

    [IntegrationFact]
    public async Task Guests_and_other_customers_cannot_use_somebody_elses_draft()
    {
        var tools = Tools();
        await BuildConfirmedDraftAsync(tools);

        var guest = await Call(tools, Turn(2, "ok", guest: true), "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 1 });
        Assert.Contains("not signed in", guest["error"]!.GetValue<string>());
        var guestPlace = await Call(tools, Turn(2, "ok", guest: true), "place_order");
        Assert.Contains("not signed in", guestPlace["error"]!.GetValue<string>());

        // Somebody with the same conversation id (for example a guessed id) gets no draft and cannot place it.
        var stranger = Turn(2, "xác nhận", _other);
        var show = await Call(tools, stranger, "draft_order_show");
        Assert.False(show["hasDraft"]!.GetValue<bool>());
        var place = await Call(tools, stranger, "place_order");
        Assert.Contains("no draft order", place["error"]!.GetValue<string>());
        Assert.Equal(0, await _db.InTenantAsync(_tenant, ctx => ctx.Orders.CountAsync()));
    }

    [IntegrationFact]
    public async Task Bad_input_stock_and_limits_are_rejected_with_a_helpful_error()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools(new AiOptions { OrderMaxUnits = 4, OrderMaxTotalVnd = 700_000 });
        var t = Turn(1, "mua");

        Assert.Contains("quantity must be", (await Call(tools, t, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 9 }))["error"]!.GetValue<string>());
        Assert.Contains("Product not found", (await Call(tools, t, "draft_order_add_item", new { product_slug = "khong-co", variant_name = "M", quantity = 1 }))["error"]!.GetValue<string>());

        var ambiguous = await Call(tools, t, "draft_order_add_item", new { product_slug = Slug, variant_name = "L", quantity = 1 });   // Đen / L and Trắng / L
        Assert.Contains("Several variants", ambiguous["error"]!.GetValue<string>());
        var none = await Call(tools, t, "draft_order_add_item", new { product_slug = Slug, quantity = 1 });                            // three variants, none named
        Assert.Contains("Which variant", none["error"]!.GetValue<string>());

        var soldOut = await Call(tools, t, "draft_order_add_item", new { product_slug = Slug, variant_name = "Trắng L", quantity = 1 });
        Assert.Contains("sold out", soldOut["error"]!.GetValue<string>());
        var inStock = soldOut["inStockVariants"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "Đen / L", "Đen / M" }, inStock.OrderBy(x => x).ToArray());

        var tooMuchStock = await Call(Tools(), t, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 6 });   // 5 in stock, default limits
        Assert.Contains("Only 5 left", tooMuchStock["error"]!.GetValue<string>());

        var okFour = await Call(tools, t, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 4 });   // 600,000: within both limits
        Assert.True(okFour["ok"]!.GetValue<bool>(), okFour.ToJsonString());
        var tooMany = await Call(tools, t, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / L", quantity = 1 });
        Assert.Contains("at most 4 items", tooMany["error"]!.GetValue<string>());

        // Only the money limit is hit here: 4 x 150,000 = 600,000, one more would be 750,000.
        var lowUnits = Tools(new AiOptions { OrderMaxUnits = 10, OrderMaxTotalVnd = 700_000 });
        var tooExpensive = await Call(lowUnits, t, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / L", quantity = 1 });
        Assert.Contains("limited to 700.000đ", tooExpensive["error"]!.GetValue<string>());

        // Delivery details are validated, and an address outside every zone is refused.
        Assert.Contains("phone", (await Call(tools, t, "draft_order_set_delivery", new { ship_name = "An", ship_phone = "12345", ship_address = Address }))["error"]!.GetValue<string>());
        Assert.Contains("full address", (await Call(tools, t, "draft_order_set_delivery", new { ship_name = "An", ship_phone = "0901234567", ship_address = "Q1" }))["error"]!.GetValue<string>());
        Assert.Contains("no delivery zone", (await Call(tools, t, "draft_order_set_delivery", new { ship_name = "An", ship_phone = "0901234567", ship_address = "5 Tran Phu, Da Nang" }))["error"]!.GetValue<string>());
    }

    [IntegrationFact]
    public async Task Stock_taken_by_somebody_else_in_the_meantime_blocks_the_order_and_the_customer_hears_why()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools();
        await BuildConfirmedDraftAsync(tools, qty: 5);       // all 5 of Đen / M

        // Another customer buys one in the meantime (through the website cart).
        await _cart.SetItemAsync(_tenant, _other, new SetCartItemRequest { VariantId = _blackM, Quantity = 1 }, default);
        await new CheckoutService(_db, new NullMailer(), NullLogger<CheckoutService>.Instance).PlaceAsync(_tenant, _other,
            new PlaceOrderRequest { ShipName = "Tran Binh", ShipPhone = "0907654321", ShipAddress = "1 Nguyen Hue, Ha Noi" }, default);

        var t2 = Turn(2, "xác nhận");
        var result = await Call(tools, t2, "place_order");
        Assert.Contains("chỉ còn 4", result["error"]!.GetValue<string>());
        Assert.Equal(1, await _db.InTenantAsync(_tenant, ctx => ctx.Orders.CountAsync()));   // only the other customer's order exists
        Assert.Null(t2.PlacedOrder);
    }

    [IntegrationFact]
    public async Task At_most_a_few_orders_per_hour_can_be_placed_through_the_assistant()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools(new AiOptions { OrderMaxPerHour = 1 });
        await BuildConfirmedDraftAsync(tools, qty: 1);
        Assert.True((await Call(tools, Turn(2, "ok"), "place_order"))["ok"]!.GetValue<bool>());

        var t3 = Turn(3, "mua thêm áo");
        await Call(tools, t3, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 1 });
        await Call(tools, t3, "draft_order_set_delivery", new { ship_name = "Nguyen An", ship_phone = "0901234567", ship_address = Address });
        await EndTurn(tools, t3);
        var second = await Call(tools, Turn(4, "ok"), "place_order");
        var error = second["error"]!.GetValue<string>();
        Assert.Contains("maximum number of orders", error);
        Assert.Contains("do not say you have contacted anyone unless you call request_human", error);
    }

    [IntegrationFact]
    public async Task Cancelling_discards_the_draft_and_nothing_is_ordered()
    {
        var tools = Tools();
        await BuildConfirmedDraftAsync(tools);
        var t2 = Turn(2, "thôi không mua nữa");
        Assert.True((await Call(tools, t2, "draft_order_cancel"))["ok"]!.GetValue<bool>());
        Assert.Null(await EndTurn(tools, t2));                // nothing to show any more
        var place = await Call(tools, Turn(3, "ok"), "place_order");
        Assert.Contains("no draft order", place["error"]!.GetValue<string>());
        Assert.Equal(0, await _db.InTenantAsync(_tenant, ctx => ctx.Orders.CountAsync()));
    }

    [IntegrationFact]
    public async Task Placing_lines_directly_leaves_the_cart_alone_and_the_normal_checkout_still_clears_it()
    {
        var checkout = new CheckoutService(_db, new NullMailer(), NullLogger<CheckoutService>.Instance);
        await _inventory.AdjustAsync(_tenant, Guid.NewGuid(), new AdjustStockRequest { VariantId = _whiteL, Delta = 3 }, default);
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _blackL, Quantity = 1 }, default);
        var request = new PlaceOrderRequest { ShipName = "Nguyen An", ShipPhone = "0901234567", ShipAddress = Address };

        var quote = await checkout.QuoteLinesAsync(_tenant, _user, new[] { (_whiteL, 2) }, default);
        Assert.Equal(320_000, quote.SubtotalVnd);
        Assert.True(quote.CanCheckout);

        var viaLines = await checkout.PlaceLinesAsync(_tenant, _user, new[] { (_whiteL, 2) }, request, "assistant", default);
        Assert.Equal(320_000, viaLines.SubtotalVnd);
        Assert.Single((await _cart.GetAsync(_tenant, _user, default)).Lines);

        await checkout.PlaceAsync(_tenant, _user, request, default);
        Assert.Empty((await _cart.GetAsync(_tenant, _user, default)).Lines);

        var missing = await Assert.ThrowsAsync<AppException>(() => checkout.QuoteLinesAsync(_tenant, _user, new[] { (Guid.NewGuid(), 1) }, default));
        Assert.Equal(404, missing.Status);
    }

    // ---------------- delivery ----------------

    [IntegrationFact]
    public async Task Delivery_estimates_reach_guests_the_shipping_policy_and_order_status()
    {
        var tools = Tools();
        var before = await Call(tools, Turn(1, "bao giờ giao", guest: true), "estimate_delivery", new { address = Address });
        Assert.False(before["configured"]!.GetValue<bool>());
        var policyBefore = await Call(tools, Turn(1, "ship", guest: true), "get_shipping_policy");
        Assert.Contains("Not configured", policyBefore["deliveryTime"]!.GetValue<string>());

        await ConfigureDeliveryAsync();
        var hcm = await Call(tools, Turn(1, "bao giờ giao", guest: true), "estimate_delivery", new { address = Address });
        Assert.True(hcm["serviceable"]!.GetValue<bool>());
        Assert.Equal("Nội thành TP.HCM", hcm["zone"]!.GetValue<string>());
        Assert.Equal(1, hcm["minDays"]!.GetValue<int>());
        Assert.Equal(17, hcm["cutoffHour"]!.GetValue<int>());
        Assert.Equal("Giao 8h-20h", hcm["deliveryWindow"]!.GetValue<string>());

        var nowhere = await Call(tools, Turn(1, "x", guest: true), "estimate_delivery", new { address = "Da Nang" });
        Assert.False(nowhere["serviceable"]!.GetValue<bool>());

        var policy = await Call(tools, Turn(1, "ship", guest: true), "get_shipping_policy");
        var zones = policy["deliveryTime"]!["zones"]!.AsArray();
        Assert.Equal(2, zones.Count);
        Assert.Equal("Nội thành TP.HCM", zones[0]!["name"]!.GetValue<string>());

        // An order that is on its way carries an estimate counted from the day it was placed.
        await _db.InTenantAsync(_tenant, async ctx =>
        {
            var account = await ctx.CustomerAccounts.SingleAsync(a => a.UserId == _user);
            ctx.Orders.Add(new Order { TenantId = _tenant, Number = "OD261201-ETA11", CustomerAccountId = account.Id, ShipName = "Nguyen An", ShipPhone = "0901234567", ShipAddress = Address, Status = OrderStatus.Shipped });
            ctx.Orders.Add(new Order { TenantId = _tenant, Number = "OD261201-ETA22", CustomerAccountId = account.Id, ShipName = "Nguyen An", ShipPhone = "0901234567", ShipAddress = Address, Status = OrderStatus.Delivered });
            return true;
        });
        var shipped = await Call(tools, Turn(1, "đơn của mình đâu", _user), "get_order_status", new { order_number = "OD261201-ETA11" });
        Assert.Equal("Nội thành TP.HCM", shipped["estimatedDelivery"]!["zone"]!.GetValue<string>());
        var delivered = await Call(tools, Turn(1, "đơn của mình đâu", _user), "get_order_status", new { order_number = "OD261201-ETA22" });
        Assert.Null(delivered["estimatedDelivery"]);
    }

    // ---------------- complaints ----------------

    [IntegrationFact]
    public async Task A_complaint_is_filed_through_the_assistant_and_the_ticket_number_is_shown_by_the_server()
    {
        await _db.InTenantAsync(_tenant, async ctx =>
        {
            var account = await ctx.CustomerAccounts.SingleAsync(a => a.UserId == _user);
            ctx.Orders.Add(new Order { TenantId = _tenant, Number = "OD261201-CMP11", CustomerAccountId = account.Id, ShipName = "Nguyen An", ShipPhone = "0901234567", ShipAddress = Address });
            return true;
        });
        var tools = Tools();
        var t = Turn(1, "áo bị rách");

        Assert.Contains("kind must be", (await Call(tools, t, "create_complaint", new { kind = "angry", description = "Áo bị rách ở tay áo", desired_resolution = "refund" }))["error"]!.GetValue<string>());
        Assert.Contains("desired_resolution must be", (await Call(tools, t, "create_complaint", new { kind = "defective", description = "Áo bị rách ở tay áo", desired_resolution = "money" }))["error"]!.GetValue<string>());
        Assert.Contains("at least 10", (await Call(tools, t, "create_complaint", new { kind = "defective", description = "rách", desired_resolution = "refund" }))["error"]!.GetValue<string>());
        Assert.Contains("Order not found", (await Call(tools, t, "create_complaint", new { order_number = "OD000000-NOPE1", kind = "defective", description = "Áo bị rách ở tay áo", desired_resolution = "refund" }))["error"]!.GetValue<string>());

        var made = await Call(tools, t, "create_complaint", new { order_number = "od261201-cmp11", kind = "defective", description = "Áo bị rách ở tay áo khi mới mở hộp", desired_resolution = "exchange" });
        Assert.True(made["ok"]!.GetValue<bool>(), made.ToJsonString());
        var number = made["number"]!.GetValue<string>();
        Assert.StartsWith("KN", number);
        Assert.Equal(number, t.ComplaintNumber);

        // The model forgot to quote the number: the server adds it. If the model quoted it, nothing is repeated.
        var note = await tools.ClosingNoteAsync(t, "Mình đã tạo phiếu cho bạn.", default);
        Assert.Contains(number, note);
        Assert.Null(await tools.ClosingNoteAsync(t, $"Mã phiếu của bạn là {number}.", default));

        var duplicate = await Call(tools, Turn(2, "lại là áo rách"), "create_complaint", new { order_number = "OD261201-CMP11", kind = "defective", description = "Áo bị rách ở tay áo khi mới mở hộp", desired_resolution = "refund" });
        Assert.Contains(number, duplicate["error"]!.GetValue<string>());

        var mine = await Call(tools, Turn(3, "phiếu của mình"), "get_my_complaints");
        var row = Assert.Single(mine["complaints"]!.AsArray());
        Assert.Equal(number, row!["number"]!.GetValue<string>());
        Assert.Equal("Defective", row["kind"]!.GetValue<string>());
        Assert.Equal("New", row["status"]!.GetValue<string>());

        var guest = await Call(tools, Turn(1, "x", guest: true), "create_complaint", new { kind = "late", description = "Giao hàng quá chậm rồi", desired_resolution = "apology" });
        Assert.Contains("not signed in", guest["error"]!.GetValue<string>());
        var stranger = await Call(tools, Turn(1, "x", _other), "get_my_complaints");
        Assert.Empty(stranger["complaints"]!.AsArray());       // somebody else's tickets are not visible
    }

    // ---------------- cart and "the same as last time" ----------------

    [IntegrationFact]
    public async Task The_cart_can_be_read_and_is_emptied_only_when_the_customer_asks_for_it()
    {
        var tools = Tools();
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _blackM, Quantity = 2 }, default);
        await _cart.SetItemAsync(_tenant, _other, new SetCartItemRequest { VariantId = _blackL, Quantity = 1 }, default);

        var cart = await Call(tools, Turn(1, "giỏ hàng của mình có gì?"), "get_my_cart");
        Assert.False(cart["isEmpty"]!.GetValue<bool>());
        var line = Assert.Single(cart["items"]!.AsArray());
        Assert.Equal(2, line!["quantity"]!.GetValue<int>());
        Assert.Equal(300_000, cart["subtotalVnd"]!.GetValue<long>());

        // A message that does not ask for it cannot empty the cart, whatever the model decides.
        var refused = await Call(tools, Turn(2, "cảm ơn nhé"), "clear_my_cart");
        Assert.Contains("does not clearly ask", refused["error"]!.GetValue<string>());
        Assert.Single((await _cart.GetAsync(_tenant, _user, default)).Lines);

        var cleared = await Call(tools, Turn(3, "Dọn sạch giỏ hàng giúp mình"), "clear_my_cart");
        Assert.True(cleared["ok"]!.GetValue<bool>(), cleared.ToJsonString());
        Assert.Equal(1, cleared["removedLines"]!.GetValue<int>());
        Assert.Equal(2, cleared["removedItems"]!.GetValue<int>());
        Assert.Empty((await _cart.GetAsync(_tenant, _user, default)).Lines);
        Assert.Single((await _cart.GetAsync(_tenant, _other, default)).Lines);               // somebody else's cart is untouched

        Assert.Equal(0, (await Call(tools, Turn(4, "xóa giỏ hàng"), "clear_my_cart"))["removedLines"]!.GetValue<int>());
        Assert.True((await Call(tools, Turn(5, "giỏ hàng"), "get_my_cart"))["isEmpty"]!.GetValue<bool>());

        var guest = await Call(tools, Turn(1, "dọn giỏ hàng", guest: true), "clear_my_cart");
        Assert.Contains("not signed in", guest["error"]!.GetValue<string>());
    }

    [IntegrationFact]
    public async Task Checking_out_the_cart_builds_a_draft_and_the_ordered_items_leave_the_cart_only_when_the_order_is_placed()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools();
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _blackM, Quantity = 2 }, default);
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _blackL, Quantity = 1 }, default);

        var t1 = Turn(1, "Thanh toán các sản phẩm trong giỏ hàng giúp mình");
        var draft = await Call(tools, t1, "draft_order_from_cart");
        Assert.True(draft["fromCart"]!.GetValue<bool>(), draft.ToJsonString());
        Assert.Equal(2, draft["draft"]!["items"]!.AsArray().Count);
        Assert.Contains("giao hàng", draft["draft"]!["missing"]!.AsArray().Single()!.GetValue<string>());   // the delivery details are still missing

        Assert.True((await Call(tools, t1, "draft_order_set_delivery", new { ship_name = "Nguyen An", ship_phone = "0901234567", ship_address = Address }))["ok"]!.GetValue<bool>());
        Assert.NotNull(await EndTurn(tools, t1));
        Assert.Equal(2, (await _cart.GetAsync(_tenant, _user, default)).Lines.Count);           // nothing changes in the cart before the order exists

        var placed = await Call(tools, Turn(2, "xác nhận"), "place_order");
        Assert.True(placed["ok"]!.GetValue<bool>(), placed.ToJsonString());
        Assert.Empty((await _cart.GetAsync(_tenant, _user, default)).Lines);
        var order = await _db.InTenantAsync(_tenant, ctx => ctx.Orders.AsNoTracking().Include(o => o.Items).SingleAsync());
        Assert.Equal(3, order.Items.Sum(i => i.Quantity));

        var empty = await Call(tools, Turn(3, "thanh toán giỏ hàng"), "draft_order_from_cart");
        Assert.Contains("cart is empty", empty["error"]!.GetValue<string>());
    }

    [IntegrationFact]
    public async Task Only_the_items_that_were_ordered_leave_the_cart()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools();
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _blackM, Quantity = 2 }, default);
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _blackL, Quantity = 1 }, default);

        var t1 = Turn(1, "Đặt giỏ hàng nhưng chỉ lấy 1 áo đen M thôi");
        await Call(tools, t1, "draft_order_from_cart");
        await Call(tools, t1, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / L", quantity = 0 });
        await Call(tools, t1, "draft_order_add_item", new { product_slug = Slug, variant_name = "Đen / M", quantity = 1 });
        await Call(tools, t1, "draft_order_set_delivery", new { ship_name = "Nguyen An", ship_phone = "0901234567", ship_address = Address });
        Assert.NotNull(await EndTurn(tools, t1));
        Assert.True((await Call(tools, Turn(2, "ok"), "place_order"))["ok"]!.GetValue<bool>());

        var left = (await _cart.GetAsync(_tenant, _user, default)).Lines.ToDictionary(l => l.VariantId, l => l.Quantity);
        Assert.Equal(2, left.Count);
        Assert.Equal(1, left[_blackM]);          // two black M were in the cart, one was ordered
        Assert.Equal(1, left[_blackL]);          // the black L was not ordered, so it stays
    }

    [IntegrationFact]
    public async Task An_earlier_order_can_be_ordered_again_with_its_delivery_details_which_the_model_never_sees()
    {
        await ConfigureDeliveryAsync();
        var tools = Tools();

        await BuildConfirmedDraftAsync(tools, qty: 2);
        var first = await Call(tools, Turn(2, "ok"), "place_order");
        Assert.True(first["ok"]!.GetValue<bool>(), first.ToJsonString());
        var number = first["orderNumber"]!.GetValue<string>();

        var t3 = Turn(3, "Đặt lại đơn gần nhất giống lần trước, giao về địa chỉ cũ nhé");
        var again = await Call(tools, t3, "draft_order_from_order");
        Assert.Equal(number, again["reorderedFrom"]!.GetValue<string>());
        var item = Assert.Single(again["draft"]!["items"]!.AsArray());
        Assert.Equal(2, item!["quantity"]!.GetValue<int>());

        var delivery = await Call(tools, t3, "draft_order_use_saved_delivery");
        Assert.True(delivery["ok"]!.GetValue<bool>(), delivery.ToJsonString());
        Assert.Equal("Nguyen An", delivery["recipientName"]!.GetValue<string>());
        var shownToModel = delivery.ToJsonString();
        Assert.DoesNotContain("0901234567", shownToModel);                                      // the phone and the address stay out of the model's reach...
        Assert.DoesNotContain("Le Loi", shownToModel);

        var summary = await EndTurn(tools, t3);
        Assert.Contains("Giao tới: Nguyen An, 0901234567, " + Address, summary);                 // ...but the customer sees them and confirms them
        var second = await Call(tools, Turn(4, "ok"), "place_order");
        Assert.True(second["ok"]!.GetValue<bool>(), second.ToJsonString());
        Assert.Equal(2, await _db.InTenantAsync(_tenant, ctx => ctx.Orders.CountAsync()));
    }

    [IntegrationFact]
    public async Task Without_an_earlier_order_there_is_nothing_to_repeat_and_nothing_to_copy()
    {
        var tools = Tools();
        var none = await Call(tools, Turn(1, "đặt lại đơn trước"), "draft_order_from_order");
        Assert.Contains("no earlier order", none["error"]!.GetValue<string>());
        var noDelivery = await Call(tools, Turn(1, "địa chỉ như lần trước"), "draft_order_use_saved_delivery");
        Assert.Contains("no earlier order", noDelivery["error"]!.GetValue<string>());
        var missing = await Call(tools, Turn(1, "đặt lại"), "draft_order_from_order", new { order_number = "OD000000-NOPE1" });
        Assert.Contains("No order with this number", missing["error"]!.GetValue<string>());
    }
}
