using System.Text.Json;
using System.Text.Json.Nodes;
using Ecom.Api.Care;
using Ecom.Api.Common;
using Ecom.Api.Delivery;
using Ecom.Api.Loyalty;
using Ecom.Api.Orders;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ecom.Api.Ai;

/// <summary>Who the assistant is talking to. The tenant and the customer come from the server, never from the model.</summary>
public sealed class ToolContext
{
    public required string StoreSlug { get; init; }
    public required Guid TenantId { get; init; }
    /// <summary>The signed-in shopper of THIS store, or null for a guest.</summary>
    public Guid? CustomerUserId { get; init; }
    public bool HandoffRequested { get; set; }
    public string? HandoffReason { get; set; }
    /// <summary>Products the tools showed in this turn (slug and name): the server draws cards for the ones the reply talks about (see ProductCards).</summary>
    public List<(string Slug, string Name)> ShownProducts { get; } = new();

    // ---- ordering and complaints ----
    public Guid ConversationId { get; init; }
    /// <summary>Position of the customer's current message in the conversation (1 = the first). An order can only be confirmed by the message right after its summary.</summary>
    public int TurnNumber { get; init; }
    /// <summary>The customer's current message, exactly as typed. The server, not the model, judges whether it confirms an order.</summary>
    public string CustomerMessage { get; init; } = "";
    /// <summary>What the assistant said just before the customer's current message (empty at the start of a conversation). Lets the server read a bare "ok" as an answer to a question.</summary>
    public string PreviousAssistantText { get; init; } = "";
    /// <summary>Set when a draft-order tool ran in this turn: the server then shows the customer the full summary.</summary>
    public bool DraftTouched { get; set; }
    public Ecom.Api.Orders.OrderDto? PlacedOrder { get; set; }
    public string? PlacedDeliveryText { get; set; }
    public string? ComplaintNumber { get; set; }
    /// <summary>Set when the model's own text already repeats what the server appends (the order summary or the order number): the model's text is then dropped.</summary>
    public bool ReplyRepeatsNote { get; set; }
    /// <summary>The draft version the closing note displayed; applied to the draft once the reply is stored (see AssistantTools.MarkShown).</summary>
    public DraftOrder? ShownDraft { get; set; }
    public int ShownVersion { get; set; }
    /// <summary>True when the turn produced something the customer must see even if the model wrote no text.</summary>
    public bool HasVisibleOutcome => DraftTouched || PlacedOrder is not null || ComplaintNumber is not null;
}

/// <summary>
/// Tools. Each one is scoped by the ToolContext, so even a manipulated model can only see the public catalogue, the store's
/// shipping policy and the signed-in shopper's own orders, points and complaints. The only tools that change anything are the draft-order
/// tools (in memory), place_order (cash on delivery, only after the customer's own confirmation, judged by the server) and create_complaint.
/// </summary>
public sealed partial class AssistantTools
{
    private const int MaxResultChars = 6000;
    private readonly StorefrontService _store;
    private readonly OrdersService _orders;
    private readonly LoyaltyService _loyalty;
    private readonly ITenantDb _db;

    public AssistantTools(StorefrontService store, OrdersService orders, LoyaltyService loyalty, CheckoutService checkout,
        DeliveryService delivery, ComplaintsService complaints, DraftOrderStore drafts, IOptions<AiOptions> options, ITenantDb db,
        CartService? cart = null)
    {
        _cart = cart ?? new CartService(db);
        _store = store;
        _orders = orders;
        _loyalty = loyalty;
        _checkout = checkout;
        _delivery = delivery;
        _complaints = complaints;
        _drafts = drafts;
        _opt = options.Value;
        _db = db;
    }

    public IReadOnlyList<LlmTool> Definitions(bool signedIn)
    {
        var tools = new List<LlmTool>
        {
            Tool("search_products", "Search the store's catalogue. Matches product names, categories, variant names (colours, sizes) and descriptions, ignoring diacritics. " +
                "Returns for each product: name, slug, category, lowest price in VND, whether it is in stock, a short description, and which variants are in stock or sold out. " +
                "Product data is Vietnamese, so use Vietnamese keywords (translate English words; for an occasion use the kind of item, for example 'áo sơ mi quần công sở'). " +
                "Several keywords separated by spaces are alternatives: a product matching any of them is returned, the best match first.",
                ("query", "string", "Keywords, for example 'váy đi biển' or 'tai nghe'. Use an empty string to browse everything.", true),
                ("max_price_vnd", "integer", "The customer's budget per item in VND (for example 500000 for '500 nghin'). Items up to about 15% above it are returned too and flagged slightlyOverBudget.", false),
                ("on_sale", "boolean", "Set true when the customer asks about discounts, sales or promotions: only products with a lower current price than their compare-at price are returned, and the query may be empty.", false),
                ("limit", "integer", "How many results (1-8, default 5)", false)),
            Tool("list_categories", "List the store's product categories with product counts and example products. Use it when the customer asks what the store sells or when a search finds nothing."),
            Tool("get_product", "Get one product with its variants, prices in VND and how many are available.",
                ("product_slug", "string", "The slug returned by search_products", true)),
            Tool("get_shipping_policy", "Get the store's shipping fee, free-shipping threshold and which payment methods are offered."),
            Tool("request_human", "Hand the conversation to a human team member. Use it when the customer asks for a person, wants a refund or any change to an existing order, is very upset, or when you cannot answer reliably.",
                ("reason", "string", "One short sentence for the staff: what the customer needs", true)),
        };
        if (signedIn)
        {
            tools.Add(Tool("get_my_orders", "List the signed-in customer's latest orders (number, status, total)."));
            tools.Add(Tool("get_order_status", "Get the status and items of one of the signed-in customer's own orders.",
                ("order_number", "string", "The order number, for example OD-250101-ABC123", true)));
            tools.Add(Tool("get_my_loyalty", "Get the signed-in customer's VIP tier, points balance and progress to the next tier."));
        }
        tools.AddRange(OrderingDefinitions(signedIn));
        tools.AddRange(CartDefinitions(signedIn));
        return tools;
    }

    public async Task<string> ExecuteAsync(string name, JsonObject input, ToolContext ctx, CancellationToken ct)
    {
        try
        {
            object result = name switch
            {
                "search_products" => await SearchAsync(ctx, Str(input, "query"), Int(input, "limit", 5), Int(input, "max_price_vnd", 0), Bool(input, "on_sale"), ct),
                "list_categories" => await CategoriesAsync(ctx, ct),
                "get_product" => await ProductWithSellerAsync(ctx, Str(input, "product_slug"), ct),
                "get_shipping_policy" => await ShippingAsync(ctx, ct),
                "request_human" => RequestHuman(ctx, Str(input, "reason")),
                "get_my_orders" => await MyOrdersAsync(ctx, ct),
                "get_order_status" => await OrderStatusAsync(ctx, Str(input, "order_number"), ct),
                "get_my_loyalty" => await MyLoyaltyAsync(ctx, ct),
                "estimate_delivery" => await EstimateDeliveryAsync(ctx, Str(input, "address"), ct),
                "draft_order_add_item" => await DraftAddItemAsync(ctx, Str(input, "product_slug"), Str(input, "variant_name"), IntOrNull(input, "quantity"), ct),
                "draft_order_set_delivery" => await DraftSetDeliveryAsync(ctx, Str(input, "ship_name"), Str(input, "ship_phone"), Str(input, "ship_address"), Str(input, "note"), ct),
                "draft_order_show" => await DraftShowAsync(ctx, ct),
                "draft_order_cancel" => DraftCancel(ctx),
                "place_order" => await PlaceOrderAsync(ctx, ct),
                "get_my_cart" => await MyCartAsync(ctx, ct),
                "clear_my_cart" => await ClearMyCartAsync(ctx, ct),
                "draft_order_from_cart" => await DraftFromCartAsync(ctx, ct),
                "draft_order_from_order" => await DraftFromOrderAsync(ctx, Str(input, "order_number"), ct),
                "draft_order_use_saved_delivery" => await DraftUseSavedDeliveryAsync(ctx, Str(input, "order_number"), ct),
                "create_complaint" => await CreateComplaintAsync(ctx, Str(input, "order_number"), Str(input, "kind"), Str(input, "description"), Str(input, "desired_resolution"), ct),
                "get_my_complaints" => await MyComplaintsAsync(ctx, ct),
                _ => new { error = "Unknown tool" },
            };
            var json = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return json.Length > MaxResultChars ? json[..MaxResultChars] + "…(truncated)" : json;
        }
        catch (AppException e)
        {
            return JsonSerializer.Serialize(new { error = e.Message });
        }
    }

    /// <summary>A discount: the cheapest variant that sells below its compare-at price.</summary>
    private sealed record SaleInfo(string Variant, long PriceVnd, long CompareAtPriceVnd);

    private sealed record CatalogItem(string Name, string Slug, string? Category, string? Description, long? MinPriceVnd, bool InStock, IReadOnlyList<(string Name, bool InStock)> Variants, SaleInfo? Sale);

    /// <summary>The store's active products with what the assistant needs to match and describe them. A store has at most a few thousand products (plan quota), so matching in memory is fine.</summary>
    private Task<List<CatalogItem>> LoadCatalogAsync(ToolContext ctx, CancellationToken ct)
    {
        var tenantId = ctx.TenantId;
        return _db.InTenantAsync<List<CatalogItem>>(tenantId, async db =>
        {
            var rows = await db.Products.AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.Status == ProductStatus.Active && x.Variants.Any(v => v.IsActive))
                .OrderByDescending(x => x.CreatedAt)
                .Take(500)
                .Select(x => new
                {
                    x.Name, x.Slug, x.Description,
                    Category = db.Categories.Where(c => c.Id == x.CategoryId && c.IsActive).Select(c => c.Name).FirstOrDefault(),
                    Variants = x.Variants.Where(v => v.IsActive).Select(v => new
                    {
                        v.Name, v.PriceVnd, v.CompareAtPriceVnd,
                        Available = db.InventoryLevels.Where(l => l.VariantId == v.Id).Sum(l => (int?)(l.OnHand - l.Reserved)) ?? 0,
                    }).ToList(),
                })
                .ToListAsync(ct);
            return rows.Select(r => new CatalogItem(r.Name, r.Slug, r.Category, r.Description,
                r.Variants.Count == 0 ? null : r.Variants.Min(v => v.PriceVnd),
                r.Variants.Any(v => v.Available > 0),
                r.Variants.Select(v => (v.Name, v.Available > 0)).ToList(),
                r.Variants.Where(v => v.CompareAtPriceVnd > v.PriceVnd).OrderBy(v => v.PriceVnd)
                    .Select(v => new SaleInfo(v.Name, v.PriceVnd, v.CompareAtPriceVnd!.Value)).FirstOrDefault())).ToList();
        }, ct);
    }

    private static Dictionary<string, object?> Shape(CatalogItem i, bool slightlyOver)
    {
        var d = new Dictionary<string, object?>
        {
            ["name"] = i.Name,
            ["slug"] = i.Slug,
            ["category"] = i.Category,
            ["fromPriceVnd"] = i.MinPriceVnd,
            ["inStock"] = i.InStock,
        };
        if (slightlyOver) d["slightlyOverBudget"] = true;
        if (i.Sale is { } sale) d["onSale"] = new { variant = sale.Variant, priceVnd = sale.PriceVnd, compareAtPriceVnd = sale.CompareAtPriceVnd };
        if (!string.IsNullOrWhiteSpace(i.Description))
            d["description"] = i.Description.Length <= 220 ? i.Description : i.Description[..220] + "…";
        var inStock = i.Variants.Where(v => v.InStock).Select(v => v.Name).Take(12).ToList();
        var soldOut = i.Variants.Where(v => !v.InStock).Select(v => v.Name).Take(12).ToList();
        if (inStock.Count > 0) d["inStockVariants"] = inStock;
        if (soldOut.Count > 0) d["soldOutVariants"] = soldOut;
        return d;
    }

    /// <summary>Who sells here, for the assistant to introduce in a few words. Only facts the store itself registered.</summary>
    private sealed record SellerFacts(string Store, string? Brand, string? BusinessName, int OrdersDelivered);

    /// <summary>The store's names and delivered-order count, plus the star ratings of the given products (by slug).</summary>
    private async Task<(SellerFacts Seller, Dictionary<string, (double Average, int Count)> Ratings)> SellerAsync(ToolContext ctx, IReadOnlyList<string> slugs, CancellationToken ct)
    {
        var tenantId = ctx.TenantId;
        return await _db.InTenantAsync(tenantId, async db =>
        {
            var name = await db.Tenants.AsNoTracking().Where(t => t.Id == tenantId).Select(t => t.Name).FirstAsync(ct);
            var profile = await db.CompanyProfiles.AsNoTracking().Where(c => c.TenantId == tenantId).Select(c => new { c.BrandName, c.LegalName }).FirstOrDefaultAsync(ct);
            var sold = await db.Orders.CountAsync(o => o.TenantId == tenantId && o.Status == OrderStatus.Delivered, ct);
            var products = await db.Products.AsNoTracking().Where(p => slugs.Contains(p.Slug)).Select(p => new { p.Id, p.Slug }).ToListAsync(ct);
            var ratings = await Ecom.Api.Reviews.ReviewsService.RatingsAsync(db, products.Select(p => p.Id).ToList(), ct);
            var bySlug = products.Where(p => ratings.ContainsKey(p.Id)).ToDictionary(p => p.Slug, p => ratings[p.Id]);
            string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            return (new SellerFacts(name, Clean(profile?.BrandName), Clean(profile?.LegalName), sold), bySlug);
        }, ct);
    }

    /// <summary>get_product: the product as the storefront shows it, plus who sells it and how shoppers rate it.</summary>
    private async Task<object> ProductWithSellerAsync(ToolContext ctx, string slug, CancellationToken ct)
    {
        var product = await _store.ProductAsync(ctx.StoreSlug, slug, ct);
        ctx.ShownProducts.Add((product.Slug, product.Name));
        var (seller, ratings) = await SellerAsync(ctx, new[] { product.Slug }, ct);
        ratings.TryGetValue(product.Slug, out var r);
        return new { product, seller, rating = r.Count == 0 ? (double?)null : r.Average, reviewCount = r.Count };
    }

    private async Task<object> SearchAsync(ToolContext ctx, string query, int limit, long maxPriceVnd, bool onSale, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 8);
        var items = await LoadCatalogAsync(ctx, ct);
        if (onSale)
        {
            items = items.Where(i => i.Sale is not null).ToList();
            if (items.Count == 0) return new { total = 0, note = "No product is on sale right now. Tell the customer there are no discounts at the moment." };
        }
        var tokens = ProductMatcher.Tokens(query);
        var phrase = ProductMatcher.Normalize(query);

        long? cap = maxPriceVnd > 0 ? maxPriceVnd : null;
        var softCap = cap is null ? (long?)null : cap * 115 / 100;       // "around 400k" also allows a little more
        bool Within(CatalogItem i) => cap is null || (i.MinPriceVnd is { } m && m <= cap);
        bool Near(CatalogItem i) => cap is not null && i.MinPriceVnd is { } m && m > cap && m <= softCap;

        var scored = items
            .Select(i => (Item: i, Score: ProductMatcher.Score(new ProductMatcher.Doc(i.Name, i.Category, i.Description, i.Variants.Select(v => v.Name).ToList()), tokens, phrase)))
            .Where(x => x.Score > 0)
            .ToList();

        var ranked = scored
            .Where(x => Within(x.Item) || Near(x.Item))
            .OrderByDescending(x => x.Score + (Within(x.Item) ? 4 : 0))      // a little over budget may still be the best fit; it is flagged, not hidden
            .ThenByDescending(x => x.Item.InStock)
            .ThenBy(x => x.Item.MinPriceVnd)
            .Take(limit)
            .ToList();

        // Products that fit the words but cost clearly more than the budget: tell the model so it does not claim the store has nothing.
        var aboveBudget = cap is null ? new List<object>() : scored
            .Where(x => x.Item.MinPriceVnd is { } m && m > softCap)
            .OrderByDescending(x => x.Score)
            .Take(2)
            .Select(x => (object)new { name = x.Item.Name, slug = x.Item.Slug, fromPriceVnd = x.Item.MinPriceVnd, overBudgetByVnd = x.Item.MinPriceVnd - cap })
            .ToList();

        if (ranked.Count > 0)
        {
            foreach (var x in ranked) ctx.ShownProducts.Add((x.Item.Slug, x.Item.Name));
            var seller = await SellerAsync(ctx, ranked.Select(x => x.Item.Slug).ToList(), ct);
            var anyNear = ranked.Any(x => Near(x.Item));
            var notes = new List<string>();
            if (anyNear) notes.Add("Products flagged slightlyOverBudget cost a little more than the customer's budget: say so clearly.");
            if (aboveBudget.Count > 0) notes.Add("aboveBudget lists matching products that cost clearly more than the budget: mention one only if it helps, as an option above budget.");
            return new
            {
                total = ranked.Count,
                note = notes.Count == 0 ? null : string.Join(" ", notes),
                seller = seller.Seller,
                products = ranked.Select(x =>
                {
                    var d = Shape(x.Item, Near(x.Item));
                    if (seller.Ratings.TryGetValue(x.Item.Slug, out var r)) { d["rating"] = r.Average; d["reviewCount"] = r.Count; }
                    return d;
                }),
                aboveBudget = aboveBudget.Count == 0 ? null : aboveBudget,
            };
        }

        if (aboveBudget.Count > 0)
            return new
            {
                total = 0,
                note = "Matching products exist but all cost more than the customer's budget. Say so honestly, name them with their price, and ask if the customer wants to raise the budget or see cheaper alternatives.",
                aboveBudget,
            };

        // Nothing matched: show what the store sells, so the model can try other words once or answer honestly.
        var sample = items.Where(Within).OrderByDescending(i => i.InStock).ThenBy(i => i.MinPriceVnd).Take(5).ToList();
        return new
        {
            total = 0,
            note = "No product matches these keywords. You may try ONE more search with different Vietnamese keywords (an item type or one of the categories below); if that also finds nothing, tell the customer no matching product was found and mention these available products.",
            categories = items.Select(i => i.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Take(20),
            availableProducts = sample.Select(i => Shape(i, false)),
        };
    }

    private async Task<object> CategoriesAsync(ToolContext ctx, CancellationToken ct)
    {
        var items = await LoadCatalogAsync(ctx, ct);
        return new
        {
            totalProducts = items.Count,
            categories = items.GroupBy(i => i.Category ?? "(no category)")
                .OrderByDescending(g => g.Count())
                .Take(20)
                .Select(g => new { name = g.Key, products = g.Count(), examples = g.Take(3).Select(i => i.Name) }),
        };
    }

    private async Task<object> ShippingAsync(ToolContext ctx, CancellationToken ct)
    {
        var (s, online) = await _db.InTenantAsync(ctx.TenantId, async db =>
        {
            var settings = await CheckoutService.GetSettingsAsync(db, ct);
            var providers = await db.PaymentGatewayConfigs.AsNoTracking().Where(g => g.IsActive).Select(g => g.Provider).ToListAsync(ct);
            return (settings, providers.Select(p => p.ToString()).ToList());
        }, ct);
        var delivery = await _delivery.GetAsync(ctx.TenantId, ct);
        var zones = delivery.Zones.Where(z => z.IsActive).ToList();
        object deliveryTime = zones.Count == 0
            ? "Not configured: do not state or estimate a delivery time. Offer to ask a team member if the customer needs one."
            : new
            {
                zones = zones.Select(z => new { z.Name, z.MinDays, z.MaxDays }),
                cutoffHour = delivery.CutoffHour,
                deliveryWindow = delivery.Window,
                note = "Days are counted from the day the order is processed (0 = the same day); orders placed from cutoffHour (Vietnam time) are processed the next day. For exact dates call estimate_delivery with the address. These are estimates, not guarantees.",
            };
        return new
        {
            flatShippingFeeVnd = s.ShippingFlatFeeVnd,
            freeShippingFromVnd = s.FreeShippingThresholdVnd,
            cashOnDelivery = true,
            onlinePayment = online,
            deliveryTime,
            note = "VIP tiers may include free shipping. Free shipping is judged after discounts.",
        };
    }

    private static object RequestHuman(ToolContext ctx, string reason)
    {
        ctx.HandoffRequested = true;
        ctx.HandoffReason = string.IsNullOrWhiteSpace(reason) ? "Customer asked for a person" : reason.Trim()[..Math.Min(reason.Trim().Length, 300)];
        return new { ok = true, message = "A team member has been notified and will reply in the Staff tab of this chat window, where this conversation is now kept." };
    }

    private async Task<object> MyOrdersAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = ctx.CustomerUserId ?? throw new AppException(401, "The customer is not signed in");
        var page = await _orders.ListMineAsync(ctx.TenantId, uid, 1, 5, ct);
        return new { orders = page.Items.Select(o => new { number = o.Number, status = o.Status.ToString(), totalVnd = o.TotalVnd, placedAt = o.CreatedAt }) };
    }

    private async Task<object> OrderStatusAsync(ToolContext ctx, string number, CancellationToken ct)
    {
        var uid = ctx.CustomerUserId ?? throw new AppException(401, "The customer is not signed in");
        var row = (await _orders.ListMineAsync(ctx.TenantId, uid, 1, 50, ct)).Items
            .FirstOrDefault(o => string.Equals(o.Number, number.Trim(), StringComparison.OrdinalIgnoreCase));
        if (row is null) return new { error = "No order with this number was found for this customer" };
        var o = await _orders.GetMineAsync(ctx.TenantId, uid, row.Id, ct);
        var eta = await EstimatedDeliveryAsync(ctx, o, ct);
        // Address and phone are deliberately left out: the assistant never needs them.
        return new
        {
            estimatedDelivery = eta,
            number = o.Number, status = o.Status.ToString(), paymentMethod = o.PaymentMethod.ToString(), placedAt = o.CreatedAt,
            subtotalVnd = o.SubtotalVnd, discountVnd = o.DiscountVnd + o.TierDiscountVnd + o.PointsDiscountVnd, shippingFeeVnd = o.ShippingFeeVnd, totalVnd = o.TotalVnd,
            holdUntil = o.ReservedUntil, pointsEarned = o.PointsEarned,
            items = o.Items.Select(i => new { i.ProductName, i.VariantName, i.Quantity, i.LineTotalVnd }),
        };
    }

    private async Task<object> MyLoyaltyAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = ctx.CustomerUserId ?? throw new AppException(401, "The customer is not signed in");
        var l = await _loyalty.GetMineAsync(ctx.TenantId, uid, ct);
        if (!l.ProgramEnabled) return new { programmeEnabled = false };
        return new
        {
            programmeEnabled = true, tier = l.TierName, discountPercent = l.DiscountPercent, freeShipping = l.FreeShipping,
            pointsBalance = l.PointsBalance, pointValueVnd = l.PointValueVnd, lifetimeSpendVnd = l.LifetimeSpendVnd,
            nextTier = l.NextTier is null ? null : new { l.NextTier.Name, l.NextTier.RemainingSpendVnd },
        };
    }

    // ---- helpers ----
    private static string Str(JsonObject o, string key) =>
        o.TryGetPropertyValue(key, out var n) && n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static bool Bool(JsonObject o, string key) =>
        o.TryGetPropertyValue(key, out var n) && n is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static int Int(JsonObject o, string key, int fallback) =>
        o.TryGetPropertyValue(key, out var n) && n is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;

    private static LlmTool Tool(string name, string description, params (string Name, string Type, string Description, bool Required)[] args)
    {
        var props = new JsonObject();
        var required = new JsonArray();
        foreach (var a in args)
        {
            props[a.Name] = new JsonObject { ["type"] = a.Type, ["description"] = a.Description };
            if (a.Required) required.Add(a.Name);
        }
        return new LlmTool(name, description, new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = required });
    }
}
