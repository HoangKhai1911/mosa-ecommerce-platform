using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ecom.Api.Care;
using Ecom.Api.Common;
using Ecom.Api.Delivery;
using Ecom.Api.Orders;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Ai;

/// <summary>
/// Delivery estimates, the draft order, order placement and complaints.
/// How an order can come about: the model builds a draft (ids only, in memory); the SERVER shows the customer a summary built from
/// catalogue prices; the order is placed only when the customer's very next message is a clear confirmation, judged by
/// <see cref="OrderConfirmation"/> and not by the model. Cash on delivery only: no coupon, no points, no online payment.
/// </summary>
public sealed partial class AssistantTools
{
    private static readonly Regex PhonePattern = new(@"^(\+84|0)\d{9,10}$", RegexOptions.Compiled);
    private const int MaxDraftLines = 10;

    private readonly CheckoutService _checkout;
    private readonly DeliveryService _delivery;
    private readonly ComplaintsService _complaints;
    private readonly DraftOrderStore _drafts;
    private readonly AiOptions _opt;

    private IEnumerable<LlmTool> OrderingDefinitions(bool signedIn)
    {
        yield return Tool("estimate_delivery", "Estimate when an order placed now would arrive at an address, using the store's delivery zones and daily cut-off hour. " +
            "Returns the zone, the earliest and latest delivery date and whether the order would be processed the next day. If the store has not set delivery times, say you do not have that detail.",
            ("address", "string", "The delivery address, or at least the province or city (and district), as the customer wrote it", true));
        if (!signedIn) yield break;

        yield return Tool("draft_order_add_item", "Add a product to the customer's DRAFT order, change its quantity or remove it. Nothing is ordered yet. " +
            "quantity is the TOTAL wanted for that variant (0 removes it). Use the exact product_slug from the search results and the variant name (colour or size) the customer chose; " +
            $"variant_name may be empty only when the product has a single variant. An assistant order holds at most {_opt.OrderMaxUnits} items and {DraftSummary.Vnd(_opt.OrderMaxTotalVnd)}.",
            ("product_slug", "string", "The slug returned by search_products", true),
            ("variant_name", "string", "The variant the customer chose, for example 'Đen / M'", false),
            ("quantity", "integer", "Total quantity wanted for this variant; 0 removes it", true));
        yield return Tool("draft_order_set_delivery", "Save the recipient's name, phone number and full delivery address on the draft order. " +
            "Ask the customer for them first; never invent them or reuse anything the customer has not said in this conversation. " +
            "(When the customer asks to reuse the delivery details of an earlier order, call draft_order_use_saved_delivery instead.)",
            ("ship_name", "string", "Recipient's full name", true),
            ("ship_phone", "string", "Recipient's phone number, for example 0901234567", true),
            ("ship_address", "string", "Full address including street, district and province or city", true),
            ("note", "string", "Optional delivery note from the customer", false));
        yield return Tool("draft_order_show", "Show the current draft order again (items, totals, delivery). Call it whenever the customer's message is not a clear confirmation, " +
            "so that the summary is displayed again before they are asked to confirm.");
        yield return Tool("draft_order_cancel", "Throw the draft order away, for example when the customer changes their mind.");
        yield return Tool("place_order", "Place the draft order as a cash-on-delivery order. Call it ONLY when the customer's latest message clearly confirms the summary that was shown to them in your previous reply " +
            "(for example 'xác nhận', 'đặt đi', 'ok'). The server rejects the call otherwise. Never call it in the same turn in which the draft changed.");

        yield return Tool("create_complaint", "File a complaint ticket for the signed-in customer. Use it after you know what went wrong and what the customer wants. " +
            "The team follows up; you cannot decide or promise a refund or exchange.",
            ("order_number", "string", "The order the complaint is about (get_my_orders lists them); empty if it is not about an order", false),
            ("kind", "string", "One of: defective, wrong_item, missing_item, late, other", true),
            ("description", "string", "What happened, in the customer's own words (at least 10 characters)", true),
            ("desired_resolution", "string", "What the customer wants: exchange, refund, apology or other", true));
        yield return Tool("get_my_complaints", "List the signed-in customer's latest complaints with their status and any note from the team.");
    }

    private static Guid RequireUser(ToolContext ctx) => ctx.CustomerUserId ?? throw new AppException(401, "The customer is not signed in");

    private static int? IntOrNull(JsonObject o, string key)
    {
        if (!o.TryGetPropertyValue(key, out var n) || n is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue) return (int)l;
        if (v.TryGetValue<double>(out var d) && d == Math.Floor(d) && Math.Abs(d) < int.MaxValue) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }

    // ---------------- delivery ----------------

    private async Task<object> EstimateDeliveryAsync(ToolContext ctx, string address, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(address)) return new { error = "address is required" };
        var e = await _delivery.EstimateAsync(ctx.TenantId, address, DateTime.UtcNow, ct);
        if (!e.Configured)
            return new { configured = false, note = "The store has not set delivery times. Do not state or estimate any; offer to ask a team member." };
        if (!e.Serviceable)
            return new
            {
                configured = true, serviceable = false,
                note = "No delivery zone of the store matches the text of this address. That does not prove the store cannot deliver there: the address may lack the province or city, or use another spelling. Do not say or imply that the store ships there (never start with \"Yes, we ship to ...\"): say only that you cannot confirm delivery for this address. If the province or city is missing, ask for it once; you may call get_shipping_policy to see which zones the store has; otherwise offer to ask a team member. Never say the store does not deliver to a place.",
            };
        return new
        {
            configured = true, serviceable = true, zone = e.Zone, minDays = e.MinDays, maxDays = e.MaxDays,
            earliest = DraftSummary.Date(e.Earliest!.Value), latest = DraftSummary.Date(e.Latest!.Value),
            processedNextDayBecauseOfCutoff = e.AfterCutoff, cutoffHour = e.CutoffHour, deliveryWindow = e.Window,
            note = "An estimate counted from now (Vietnam time), not a guarantee.",
        };
    }

    private async Task<object?> EstimatedDeliveryAsync(ToolContext ctx, OrderDto o, CancellationToken ct)
    {
        if (o.Status is not (OrderStatus.Pending or OrderStatus.Paid or OrderStatus.Packed or OrderStatus.Shipped)) return null;
        var e = await _delivery.EstimateAsync(ctx.TenantId, o.ShipAddress, o.CreatedAt, ct);
        if (!e.Serviceable || e.Earliest is null || e.Latest is null) return null;
        return new
        {
            from = DraftSummary.Date(e.Earliest.Value), to = DraftSummary.Date(e.Latest.Value), zone = e.Zone, deliveryWindow = e.Window,
            note = "Estimate counted from the day the order was placed, not a guarantee.",
        };
    }

    // ---------------- draft order ----------------

    private sealed record VariantChoice(VariantView? Variant, object? Error);

    private static VariantChoice ResolveVariant(ProductDetail product, string name)
    {
        var all = product.Variants;
        object Menu(string message) => new
        {
            error = message,
            variants = all.Select(v => new { name = v.Name, inStock = v.Available > 0, priceVnd = v.PriceVnd }),
        };
        if (all.Count == 0) return new VariantChoice(null, new { error = "This product has no variants for sale" });
        if (string.IsNullOrWhiteSpace(name))
            return all.Count == 1 ? new VariantChoice(all[0], null) : new VariantChoice(null, Menu("Which variant does the customer want? Ask them to choose."));

        var q = ProductMatcher.Normalize(name);
        var qt = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] Words(VariantView v) => ProductMatcher.Normalize(v.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // Strictest match first: same words, then the customer's words are all in the variant name, then the variant name's words are all in the customer's.
        var passes = new Func<VariantView, bool>[]
        {
            v => ProductMatcher.Normalize(v.Name) == q,
            v => qt.Length > 0 && qt.All(t => Words(v).Contains(t)),
            v => Words(v).Length > 0 && Words(v).All(t => qt.Contains(t)),
        };
        foreach (var pass in passes)
        {
            var hits = all.Where(pass).ToList();
            if (hits.Count == 1) return new VariantChoice(hits[0], null);
            if (hits.Count > 1) return new VariantChoice(null, Menu("Several variants match. Ask the customer which one."));
        }
        return new VariantChoice(null, Menu("No variant has that name. Offer the variants listed here."));
    }

    private static IReadOnlyList<(Guid VariantId, int Quantity)> AsTuples(IEnumerable<DraftLine> lines) =>
        lines.Select(l => (l.VariantId, l.Quantity)).ToList();

    private async Task<object> DraftAddItemAsync(ToolContext ctx, string slug, string variantName, int? quantity, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        if (quantity is null || quantity < 0 || quantity > _opt.OrderMaxUnits)
            return new { error = $"quantity must be a whole number from 0 to {_opt.OrderMaxUnits}" };
        if (string.IsNullOrWhiteSpace(slug)) return new { error = "product_slug is required" };

        ProductDetail product;
        try { product = await _store.ProductAsync(ctx.StoreSlug, slug.Trim(), ct); }
        catch (AppException e) when (e.Status == 404) { return new { error = "Product not found. Use the exact slug returned by search_products." }; }

        var choice = ResolveVariant(product, variantName);
        if (choice.Variant is null) return choice.Error!;
        var variant = choice.Variant;
        var qty = quantity.Value;

        if (qty > 0 && variant.Available < qty)
            return new
            {
                error = variant.Available <= 0 ? "This variant is sold out." : $"Only {variant.Available} left of this variant.",
                inStockVariants = product.Variants.Where(v => v.Available > 0).Select(v => v.Name),
            };

        var existing = _drafts.Get(ctx.TenantId, ctx.ConversationId, uid)?.Take();
        var lines = (existing?.Lines ?? Array.Empty<DraftLine>()).Where(l => l.VariantId != variant.Id).ToList();
        if (qty > 0) lines.Add(new DraftLine(variant.Id, qty));
        if (lines.Count > MaxDraftLines) return new { error = $"An assistant order holds at most {MaxDraftLines} different products. Suggest the website for bigger orders." };
        if (lines.Sum(l => l.Quantity) > _opt.OrderMaxUnits)
            return new { error = $"An assistant order holds at most {_opt.OrderMaxUnits} items in total. Suggest ordering on the website or asking a team member for bigger orders." };

        if (lines.Count > 0)
        {
            var quote = await _checkout.QuoteLinesAsync(ctx.TenantId, uid, AsTuples(lines), ct);
            if (quote.SubtotalVnd > _opt.OrderMaxTotalVnd)
                return new { error = $"An assistant order is limited to {DraftSummary.Vnd(_opt.OrderMaxTotalVnd)}. Suggest ordering on the website or asking a team member." };
        }

        var draft = _drafts.GetOrCreate(ctx.TenantId, ctx.ConversationId, uid);
        draft.SetLines(lines, DateTime.UtcNow);
        ctx.DraftTouched = true;
        return await DraftStateAsync(ctx, uid, draft, ct);
    }

    private async Task<object> DraftSetDeliveryAsync(ToolContext ctx, string name, string phone, string address, string note, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        name = name.Trim();
        address = address.Trim();
        phone = Regex.Replace(phone, @"[\s.\-()]", "");
        if (name.Length < 2 || name.Length > 120) return new { error = "ship_name must be the recipient's full name" };
        if (!PhonePattern.IsMatch(phone)) return new { error = "ship_phone is not a valid Vietnamese phone number (for example 0901234567). Ask the customer again." };
        if (address.Length < 5 || address.Length > 500 || address.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 2)
            return new { error = "ship_address must be a full address (street, district, province or city). Ask the customer again." };
        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 300)];

        var estimate = await _delivery.EstimateAsync(ctx.TenantId, address, DateTime.UtcNow, ct);
        if (estimate.Configured && !estimate.Serviceable)
            return new
            {
                error = "The store has no delivery zone matching this address. If the address has no province or city, ask the customer to add it; otherwise say the store cannot confirm delivery there and offer to ask a team member.",
            };

        var draft = _drafts.GetOrCreate(ctx.TenantId, ctx.ConversationId, uid);
        draft.SetShipping(new DraftShipping(name, phone, address, cleanNote), DateTime.UtcNow);
        ctx.DraftTouched = true;
        return await DraftStateAsync(ctx, uid, draft, ct);
    }

    private async Task<object> DraftShowAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        var draft = _drafts.Get(ctx.TenantId, ctx.ConversationId, uid);
        if (draft is null || draft.Take() is { Lines.Count: 0, Shipping: null })
            return new { hasDraft = false, note = "There is no draft order. Ask the customer what they want to order." };
        ctx.DraftTouched = true;
        return await DraftStateAsync(ctx, uid, draft, ct);
    }

    private object DraftCancel(ToolContext ctx)
    {
        var uid = RequireUser(ctx);
        if (_drafts.Get(ctx.TenantId, ctx.ConversationId, uid) is not null) _drafts.Remove(ctx.TenantId, ctx.ConversationId);
        ctx.DraftTouched = false;                       // nothing left to show
        return new { ok = true, note = "The draft order was discarded. Nothing was ordered." };
    }

    /// <summary>What the model needs to talk about the draft. The customer sees the full summary, built by the server, under the model's reply.</summary>
    private async Task<object> DraftStateAsync(ToolContext ctx, Guid uid, DraftOrder draft, CancellationToken ct)
    {
        var view = await BuildViewAsync(ctx, uid, draft.Take(), ct);
        return new
        {
            ok = true,
            items = view.Items.Select(i => new { product = i.Product, variant = i.Variant, i.Quantity, unitPriceVnd = i.UnitPriceVnd }),
            totalVnd = view.TotalVnd,
            missing = view.Missing,
            problems = view.Problems,
            readyForConfirmation = view.Ready,
            note = "Nothing is ordered yet. The system displays the full order summary to the customer under your reply and asks for confirmation: do not list the items, prices or totals yourself and do not ask for confirmation yourself. " +
                   "If something is missing or has a problem, ask the customer for it in one short sentence. Do not call place_order in this turn.",
        };
    }

    private async Task<DraftView> BuildViewAsync(ToolContext ctx, Guid uid, DraftOrder.Snapshot snap, CancellationToken ct)
    {
        var missing = new List<string>();
        var problems = new List<string>();
        if (snap.Shipping is null) missing.Add("thông tin giao hàng (tên người nhận, số điện thoại, địa chỉ)");
        if (snap.Lines.Count == 0)
        {
            missing.Insert(0, "sản phẩm");
            return new DraftView(Array.Empty<DraftItemView>(), 0, 0, null, 0, 0, snap.Shipping, null, missing, problems);
        }

        QuoteView q;
        try { q = await _checkout.QuoteLinesAsync(ctx.TenantId, uid, AsTuples(snap.Lines), ct); }
        catch (AppException e) when (e.Status == 404)
        {
            problems.Add("có sản phẩm không còn được bán, hãy chọn lại");
            return new DraftView(Array.Empty<DraftItemView>(), 0, 0, null, 0, 0, snap.Shipping, null, missing, problems);
        }

        foreach (var l in q.Lines)
        {
            if (!l.Purchasable) problems.Add($"{l.ProductName} không còn được bán");
            else if (l.Available <= 0) problems.Add($"{l.ProductName} ({l.VariantName}) đã hết hàng");
            else if (l.Available < l.Quantity) problems.Add($"{l.ProductName} ({l.VariantName}) chỉ còn {l.Available}");
        }
        if (q.Lines.Sum(l => l.Quantity) > _opt.OrderMaxUnits) problems.Add($"đơn qua trợ lý tối đa {_opt.OrderMaxUnits} sản phẩm");
        if (q.SubtotalVnd > _opt.OrderMaxTotalVnd) problems.Add($"đơn qua trợ lý tối đa {DraftSummary.Vnd(_opt.OrderMaxTotalVnd)}");

        string? deliveryText = null;
        if (snap.Shipping is { } s)
        {
            var e = await _delivery.EstimateAsync(ctx.TenantId, s.Address, DateTime.UtcNow, ct);
            if (e.Configured && !e.Serviceable) problems.Add("cửa hàng chưa xác nhận giao được tới địa chỉ này");
            deliveryText = DraftSummary.DeliveryLine(e);
        }

        var items = q.Lines.Select(l => new DraftItemView(l.ProductName, l.VariantName, l.Quantity, l.UnitPriceVnd, l.LineTotalVnd)).ToList();
        return new DraftView(items, q.SubtotalVnd, q.TierDiscountVnd, q.TierName, q.ShippingFeeVnd, q.TotalVnd, snap.Shipping, deliveryText, missing, problems);
    }

    // ---------------- placing the order ----------------

    private async Task<object> PlaceOrderAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        var draft = _drafts.Get(ctx.TenantId, ctx.ConversationId, uid);
        if (draft is null) return new { error = "There is no draft order. Build it first with draft_order_add_item and draft_order_set_delivery." };
        var snap = draft.Take();
        if (snap.Lines.Count == 0 || snap.Shipping is null) return new { error = "The draft is not complete: it needs items and delivery details." };

        // The customer must have been shown exactly this version, and the message that confirms it must be the very next one.
        if (snap.ShownVersion != snap.Version || ctx.TurnNumber != snap.ShownTurn + 1)
            return new
            {
                error = "The customer has not confirmed this exact summary yet. Call draft_order_show so the summary is displayed, and wait for the customer's next message. Do not write the summary yourself (the system displays it) and do not place the order in this turn.",
            };
        if (!OrderConfirmation.IsAffirmative(ctx.CustomerMessage))
            return new
            {
                error = "The customer's latest message is not a clear confirmation. Answer what they asked or update the draft, then call draft_order_show. Never place the order on your own assumption.",
            };

        if (!draft.TryBeginPlacing()) return new { error = "This order is already being placed." };
        var placed = false;
        try
        {
            var view = await BuildViewAsync(ctx, uid, snap, ct);
            if (!view.Ready) return new { error = "The draft has a problem: " + string.Join("; ", view.Problems.Concat(view.Missing)) + ". Tell the customer and fix it first." };

            var recent = await _db.InTenantAsync(ctx.TenantId, async db =>
            {
                var account = await CustomersService.RequireAccountIdAsync(db, ctx.TenantId, uid, ct);
                var since = DateTime.UtcNow.AddHours(-1);
                return await db.Orders.CountAsync(o => o.CustomerAccountId == account && o.CreatedAt >= since, ct);
            }, ct);
            if (recent >= _opt.OrderMaxPerHour)
                return new { error = "This customer has already placed the maximum number of orders through the assistant in the last hour, so no new order can be placed now. Tell the customer this plainly; they can order on the website or try again later. Offer to ask a team member, and do not say you have contacted anyone unless you call request_human." };

            var s = snap.Shipping;
            var request = new PlaceOrderRequest
            {
                ShipName = s.Name, ShipPhone = s.Phone, ShipAddress = s.Address, PaymentMethod = PaymentMethod.Cod,
                Note = string.IsNullOrWhiteSpace(s.Note) ? "Đặt qua trợ lý AI" : "Đặt qua trợ lý AI. " + s.Note,
            };
            var order = await _checkout.PlaceLinesAsync(ctx.TenantId, uid, AsTuples(snap.Lines), request, "assistant", ct);
            placed = true;
            _drafts.Remove(ctx.TenantId, ctx.ConversationId);
            if (draft.FromCart)
            {
                // The customer ordered what was in the cart: those items leave it. The order is already placed, so a failure here only leaves a tidy-up undone.
                try { await _cart.RemoveOrderedAsync(ctx.TenantId, uid, AsTuples(snap.Lines), ct); }
                catch (Exception e) when (e is not OperationCanceledException) { /* best effort */ }
            }

            ctx.PlacedOrder = order;
            ctx.PlacedDeliveryText = DraftSummary.DeliveryLine(await _delivery.EstimateAsync(ctx.TenantId, s.Address, order.CreatedAt, ct));
            return new
            {
                ok = true, orderNumber = order.Number, totalVnd = order.TotalVnd, paymentMethod = "cash on delivery", status = "pending",
                note = "The order is placed. The system shows the order number, items, total and delivery estimate to the customer under your reply, so do not repeat them: thank the customer in one or two sentences and say the store will confirm the order. Promise nothing else.",
            };
        }
        finally
        {
            if (!placed) draft.EndPlacing();
        }
    }

    // ---------------- what the server adds under the model's reply ----------------

    /// <summary>
    /// The text the SERVER appends to the model's reply: the order summary after the draft changed, the confirmation after an order was
    /// placed, the ticket number after a complaint. Built from database values, so the customer never depends on the model quoting a price or a number correctly.
    /// </summary>
    public async Task<string?> ClosingNoteAsync(ToolContext ctx, string reply, CancellationToken ct)
    {
        var parts = new List<string>();
        if (ctx.PlacedOrder is { } placed)
        {
            parts.Add(DraftSummary.RenderPlaced(placed, ctx.PlacedDeliveryText));
            ctx.ReplyRepeatsNote = Repeats(reply, placed.TotalVnd, placed.Number);
        }
        else if (ctx.DraftTouched && ctx.CustomerUserId is { } uid && _drafts.Get(ctx.TenantId, ctx.ConversationId, uid) is { } draft)
        {
            var snap = draft.Take();
            var view = await BuildViewAsync(ctx, uid, snap, ct);
            parts.Add(DraftSummary.Render(view));
            ctx.ReplyRepeatsNote = Repeats(reply, view.TotalVnd, null);
            ctx.ShownDraft = draft;
            ctx.ShownVersion = snap.Version;
        }
        if (ctx.ComplaintNumber is { } number && !reply.Contains(number, StringComparison.OrdinalIgnoreCase))
            parts.Add($"Mã phiếu khiếu nại của bạn: {number}. Nhân viên cửa hàng sẽ liên hệ với bạn sớm.");
        return parts.Count == 0 ? null : NoteMarker + string.Join("\n\n", parts);
    }

    /// <summary>
    /// Starts the part of a reply that the server wrote (invisible to the customer). Chat history for the model is cut at this character,
    /// otherwise the model sees order summaries "written by itself" and starts imitating them.
    /// </summary>
    public const char NoteMarker = '\u2063';

    /// <summary>True when the model's text already contains the order summary or the order number: showing both would print everything twice.</summary>
    private static bool Repeats(string reply, long totalVnd, string? orderNumber)
    {
        if (string.IsNullOrWhiteSpace(reply)) return false;
        if (reply.Contains("Đơn hàng nháp", StringComparison.OrdinalIgnoreCase) || reply.Contains("Tổng cộng", StringComparison.OrdinalIgnoreCase)) return true;
        if (orderNumber is not null && reply.Contains(orderNumber, StringComparison.OrdinalIgnoreCase)) return true;
        var digits = Regex.Replace(reply, @"[.,\s]", "");
        return totalVnd >= 1000 && digits.Contains(totalVnd.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// One short line for the system prompt about the customer's current draft order (null when there is none), so the model knows
    /// whether the customer has just been shown a summary they may confirm. Only store product names and numbers: never the customer's address.
    /// </summary>
    public async Task<string?> DraftContextAsync(ToolContext ctx, CancellationToken ct)
    {
        if (ctx.CustomerUserId is not { } uid) return null;
        var draft = _drafts.Get(ctx.TenantId, ctx.ConversationId, uid);
        if (draft is null) return null;
        var snap = draft.Take();
        if (snap.Lines.Count == 0 && snap.Shipping is null) return null;
        var view = await BuildViewAsync(ctx, uid, snap, ct);
        var items = view.Items.Count == 0 ? "no items yet"
            : string.Join("; ", view.Items.Select(i => $"{i.Product} ({i.Variant}) x{i.Quantity}")) + $"; total {DraftSummary.Vnd(view.TotalVnd)}";
        var shown = snap.ShownVersion == snap.Version && snap.ShownTurn + 1 == ctx.TurnNumber;
        return $"The customer has a draft order: {items}; delivery details {(snap.Shipping is null ? "not given yet" : "saved")}. " + (shown
            ? "The system displayed its summary under your previous reply. If the customer's new message clearly confirms it, call place_order. If it changes something, update the draft. If it is about something else, answer it and call draft_order_show so the summary is displayed again."
            : "The customer has NOT been shown the current summary: it is displayed by the system after you use the draft tools (call draft_order_show if you changed nothing).");
    }

    /// <summary>Call after the reply that contains the summary was stored: from now on the customer's next message may confirm that version.</summary>
    public void MarkShown(ToolContext ctx)
    {
        if (ctx.ShownDraft is { } draft) draft.MarkShown(ctx.ShownVersion, ctx.TurnNumber, DateTime.UtcNow);
    }

    // ---------------- complaints ----------------

    private static readonly Dictionary<string, ComplaintKind> Kinds = new()
    {
        ["defective"] = ComplaintKind.Defective, ["damaged"] = ComplaintKind.Defective, ["broken"] = ComplaintKind.Defective,
        ["wrong item"] = ComplaintKind.WrongItem, ["wrong"] = ComplaintKind.WrongItem,
        ["missing item"] = ComplaintKind.MissingItem, ["missing"] = ComplaintKind.MissingItem,
        ["late"] = ComplaintKind.Late, ["delayed"] = ComplaintKind.Late,
        ["other"] = ComplaintKind.Other,
    };

    private static readonly Dictionary<string, ComplaintResolution> Resolutions = new()
    {
        ["exchange"] = ComplaintResolution.Exchange, ["refund"] = ComplaintResolution.Refund,
        ["apology"] = ComplaintResolution.Apology, ["other"] = ComplaintResolution.Other, ["none"] = ComplaintResolution.Other,
    };

    private async Task<object> CreateComplaintAsync(ToolContext ctx, string orderNumber, string kind, string description, string desired, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        if (!Kinds.TryGetValue(ProductMatcher.Normalize(kind), out var k))
            return new { error = "kind must be one of: defective, wrong_item, missing_item, late, other" };
        var resolution = string.IsNullOrWhiteSpace(desired) ? ComplaintResolution.Other
            : Resolutions.TryGetValue(ProductMatcher.Normalize(desired), out var r) ? r : (ComplaintResolution?)null;
        if (resolution is null) return new { error = "desired_resolution must be one of: exchange, refund, apology, other" };

        var c = await _complaints.CreateAsync(ctx.TenantId, uid,
            new NewComplaint(string.IsNullOrWhiteSpace(orderNumber) ? null : orderNumber, k, resolution.Value, description,
                ctx.ConversationId == Guid.Empty ? null : ctx.ConversationId), ct);
        ctx.ComplaintNumber = c.Number;
        return new
        {
            ok = true, number = c.Number, status = "new",
            note = "The complaint ticket was created. Tell the customer the ticket number and that the team will contact them. Do not promise a refund, an exchange or a time, and do not blame the customer or the carrier.",
        };
    }

    private async Task<object> MyComplaintsAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        var list = await _complaints.ListMineAsync(ctx.TenantId, uid, ct);
        return new
        {
            complaints = list.Select(c => new
            {
                c.Number, c.OrderNumber, kind = c.Kind.ToString(), desired = c.Desired.ToString(), status = c.Status.ToString(),
                teamNote = c.StaffNote, createdAt = c.CreatedAt,
            }),
        };
    }
}
