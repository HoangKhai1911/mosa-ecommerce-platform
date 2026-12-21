using System.Text.RegularExpressions;
using Ecom.Api.Common;
using Ecom.Api.Orders;
using Ecom.Api.Storefront;
using Ecom.Domain;

namespace Ecom.Api.Ai;

/// <summary>One line the customer wants to buy, with what the catalogue says about it right now.</summary>
public sealed record WantedLine(Guid VariantId, string Product, string Variant, int Quantity, int Available, bool Purchasable);

/// <summary>What can really be put in a draft order: the lines, what was left out and what was reduced.</summary>
public sealed record LinePlan(List<DraftLine> Lines, List<string> Skipped, List<string> Adjusted);

/// <summary>
/// The customer's cart and "the same as last time". The model can read the cart, empty it when the customer asks, and turn the cart or an
/// earlier order into the DRAFT order; the delivery details of an earlier order are copied by the server and never shown to the model
/// (the customer sees them in the summary built by the server and confirms them there).
/// </summary>
public sealed partial class AssistantTools
{
    private readonly CartService _cart;

    private IEnumerable<LlmTool> CartDefinitions(bool signedIn)
    {
        if (!signedIn) yield break;

        yield return Tool("get_my_cart", "Show what is in the signed-in customer's shopping cart on the website: products, variants, quantities, prices and any problem (sold out). " +
            "Call it whenever the customer talks about 'my cart' / 'giỏ hàng'; never guess what is in it. You cannot add single items to the cart (the customer does that on the website); " +
            "to buy something now, build a draft order instead.");
        yield return Tool("clear_my_cart", "Remove EVERY item from the customer's cart. Call it only when the customer's latest message clearly asks to empty the whole cart " +
            "(for example 'dọn sạch giỏ hàng', 'xóa hết giỏ'). If they only want to drop one product, tell them to remove it on the cart page. " +
            "The server rejects the call when the message is not such a request, and then nothing is removed.");
        yield return Tool("draft_order_from_cart", "Turn the customer's cart into the DRAFT order (replacing the items of the current draft). Use it for 'thanh toán giỏ hàng' / 'đặt các món trong giỏ'. " +
            "Nothing is ordered yet, and the cart stays as it is until the order is placed (then the ordered items leave the cart). " +
            "Items that are sold out or no longer sold are left out and listed in 'skipped'; 'adjusted' lists lines reduced to the stock that is left. " +
            "Afterwards collect the delivery details as usual.");
        yield return Tool("draft_order_from_order", "Rebuild the DRAFT order from an earlier order of the customer, for 'đặt lại đơn trước' / 'giống lần trước'. " +
            "Prices are today's prices; sold-out or discontinued items are left out and listed in 'skipped'. Nothing is ordered yet.",
            ("order_number", "string", "The earlier order's number; empty means the latest order that was not cancelled or refunded", false));
        yield return Tool("draft_order_use_saved_delivery", "Copy the recipient's name, phone and address from an earlier order of the customer into the DRAFT order. " +
            "Use it ONLY when the customer asks to reuse them ('giao về địa chỉ cũ', 'địa chỉ như lần trước'). You will not see the phone or the address: " +
            "the system shows them to the customer in the order summary under your reply, so ask the customer to check them there. " +
            "If the customer wants another recipient or address, use draft_order_set_delivery with what they tell you instead.",
            ("order_number", "string", "The earlier order to copy from; empty means the latest order", false));
    }

    // ---------------- pure helpers (unit-tested) ----------------

    /// <summary>Why a cart line cannot be bought as it is, or null.</summary>
    public static string? LineProblem(int available, bool purchasable, int quantity) =>
        !purchasable ? "no longer sold" : available <= 0 ? "sold out" : available < quantity ? $"only {available} left" : null;

    /// <summary>Keeps the lines that can be bought, reduces the ones that exceed the stock and says what was left out.</summary>
    public static LinePlan PlanLines(IEnumerable<WantedLine> wanted)
    {
        var plan = new LinePlan(new List<DraftLine>(), new List<string>(), new List<string>());
        foreach (var w in wanted)
        {
            if (w.Quantity <= 0) continue;
            var label = string.IsNullOrWhiteSpace(w.Variant) ? w.Product : $"{w.Product} ({w.Variant})";
            if (!w.Purchasable) { plan.Skipped.Add($"{label}: no longer sold"); continue; }
            if (w.Available <= 0) { plan.Skipped.Add($"{label}: sold out"); continue; }
            var quantity = Math.Min(w.Quantity, w.Available);
            if (quantity < w.Quantity) plan.Adjusted.Add($"{label}: only {quantity} left, you wanted {w.Quantity}");
            plan.Lines.Add(new DraftLine(w.VariantId, quantity));
        }
        return plan;
    }

    // ---------------- cart ----------------

    private async Task<object> MyCartAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        var cart = await _cart.GetAsync(ctx.TenantId, uid, ct);
        if (cart.Lines.Count == 0) return new { isEmpty = true, note = "The cart is empty." };
        return new
        {
            isEmpty = false,
            items = cart.Lines.Select(l => new
            {
                product = l.ProductName, variant = l.VariantName, quantity = l.Quantity,
                unitPriceVnd = l.UnitPriceVnd, lineTotalVnd = l.LineTotalVnd,
                problem = LineProblem(l.Available, l.Purchasable, l.Quantity),
            }),
            subtotalVnd = cart.SubtotalVnd,
            note = "Prices are the current catalogue prices; shipping and any discount are added at checkout. To buy these items, call draft_order_from_cart.",
        };
    }

    private async Task<object> ClearMyCartAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        if (!CartIntent.WantsClear(ctx.CustomerMessage, ctx.PreviousAssistantText))
            return new
            {
                error = "The customer's latest message does not clearly ask to empty the whole cart, so nothing was removed. " +
                        "Ask 'Bạn muốn xóa toàn bộ giỏ hàng chứ?' and call this tool again only after they answer yes.",
            };

        var cart = await _cart.GetAsync(ctx.TenantId, uid, ct);
        if (cart.Lines.Count == 0) return new { ok = true, removedLines = 0, note = "The cart was already empty." };
        await _cart.ClearAsync(ctx.TenantId, uid, ct);
        return new
        {
            ok = true, removedLines = cart.Lines.Count, removedItems = cart.Lines.Sum(l => l.Quantity),
            note = "The cart is now empty. Tell the customer in one short sentence.",
        };
    }

    private async Task<object> DraftFromCartAsync(ToolContext ctx, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        var cart = await _cart.GetAsync(ctx.TenantId, uid, ct);
        if (cart.Lines.Count == 0)
            return new { error = "The cart is empty, so there is nothing to order. Ask the customer what they would like to buy." };

        var plan = PlanLines(cart.Lines.Select(l => new WantedLine(l.VariantId, l.ProductName, l.VariantName, l.Quantity, l.Available, l.Purchasable)));
        if (plan.Lines.Count == 0)
            return new { error = "None of the items in the cart can be bought right now.", skipped = plan.Skipped };
        var problem = await DraftLimitProblemAsync(ctx, uid, plan.Lines, ct);
        if (problem is not null) return new { error = problem, note = "The customer can still check out the cart on the website." };

        var draft = _drafts.GetOrCreate(ctx.TenantId, ctx.ConversationId, uid);
        draft.SetLines(plan.Lines, DateTime.UtcNow, fromCart: true);
        ctx.DraftTouched = true;
        return new { fromCart = true, skipped = plan.Skipped, adjusted = plan.Adjusted, draft = await DraftStateAsync(ctx, uid, draft, ct) };
    }

    // ---------------- "the same as last time" ----------------

    /// <summary>One of the customer's own orders: the one with the given number, or the latest one (optionally not a cancelled or refunded one).</summary>
    private async Task<OrderDto?> FindOwnOrderAsync(ToolContext ctx, Guid uid, string orderNumber, bool skipDeadOrders, CancellationToken ct)
    {
        var rows = (await _orders.ListMineAsync(ctx.TenantId, uid, 1, 50, ct)).Items;
        var row = string.IsNullOrWhiteSpace(orderNumber)
            ? rows.FirstOrDefault(o => !skipDeadOrders || o.Status is not (OrderStatus.Cancelled or OrderStatus.Refunded))
            : rows.FirstOrDefault(o => string.Equals(o.Number, orderNumber.Trim(), StringComparison.OrdinalIgnoreCase));
        return row is null ? null : await _orders.GetMineAsync(ctx.TenantId, uid, row.Id, ct);
    }

    /// <summary>The assistant-order limits (lines, units, value) for a set of lines, or null when they fit. Same limits as draft_order_add_item.</summary>
    private async Task<string?> DraftLimitProblemAsync(ToolContext ctx, Guid uid, IReadOnlyList<DraftLine> lines, CancellationToken ct)
    {
        if (lines.Count > MaxDraftLines)
            return $"An assistant order holds at most {MaxDraftLines} different products. Suggest the website for bigger orders.";
        if (lines.Sum(l => l.Quantity) > _opt.OrderMaxUnits)
            return $"An assistant order holds at most {_opt.OrderMaxUnits} items in total. Suggest ordering on the website or asking a team member for bigger orders.";
        var quote = await _checkout.QuoteLinesAsync(ctx.TenantId, uid, AsTuples(lines), ct);
        if (quote.SubtotalVnd > _opt.OrderMaxTotalVnd)
            return $"An assistant order is limited to {DraftSummary.Vnd(_opt.OrderMaxTotalVnd)}. Suggest ordering on the website or asking a team member.";
        return null;
    }

    private async Task<object> DraftFromOrderAsync(ToolContext ctx, string orderNumber, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        var order = await FindOwnOrderAsync(ctx, uid, orderNumber, skipDeadOrders: true, ct);
        if (order is null)
            return new
            {
                error = string.IsNullOrWhiteSpace(orderNumber)
                    ? "The customer has no earlier order to repeat. Ask what they would like to buy."
                    : "No order with this number was found for this customer.",
            };

        var wanted = new List<WantedLine>();
        var gone = new List<string>();
        foreach (var item in order.Items)
        {
            try
            {
                // Quoting one line gives today's name, stock and sellability of that variant.
                var q = await _checkout.QuoteLinesAsync(ctx.TenantId, uid, new[] { (item.VariantId, item.Quantity) }, ct);
                var l = q.Lines[0];
                wanted.Add(new WantedLine(item.VariantId, l.ProductName, l.VariantName, item.Quantity, l.Available, l.Purchasable));
            }
            catch (AppException e) when (e.Status == 404)
            {
                gone.Add($"{item.ProductName} ({item.VariantName}): no longer sold");
            }
        }

        var plan = PlanLines(wanted);
        plan.Skipped.AddRange(gone);
        if (plan.Lines.Count == 0)
            return new { error = "None of the items of that order can be bought again right now.", skipped = plan.Skipped };
        var problem = await DraftLimitProblemAsync(ctx, uid, plan.Lines, ct);
        if (problem is not null) return new { error = problem };

        var draft = _drafts.GetOrCreate(ctx.TenantId, ctx.ConversationId, uid);
        draft.SetLines(plan.Lines, DateTime.UtcNow, fromCart: false);
        ctx.DraftTouched = true;
        return new { reorderedFrom = order.Number, skipped = plan.Skipped, adjusted = plan.Adjusted, draft = await DraftStateAsync(ctx, uid, draft, ct) };
    }

    private async Task<object> DraftUseSavedDeliveryAsync(ToolContext ctx, string orderNumber, CancellationToken ct)
    {
        var uid = RequireUser(ctx);
        var order = await FindOwnOrderAsync(ctx, uid, orderNumber, skipDeadOrders: false, ct);
        if (order is null)
            return new { error = "The customer has no earlier order, so there are no saved delivery details. Ask the customer for the recipient's name, phone and address." };

        var name = (order.ShipName ?? "").Trim();
        var address = (order.ShipAddress ?? "").Trim();
        var phone = Regex.Replace(order.ShipPhone ?? "", @"[\s.\-()]", "");
        if (name.Length < 2 || address.Length < 5 || !PhonePattern.IsMatch(phone))
            return new { error = "The delivery details on that order are incomplete. Ask the customer for them." };

        var estimate = await _delivery.EstimateAsync(ctx.TenantId, address, DateTime.UtcNow, ct);
        if (estimate.Configured && !estimate.Serviceable)
            return new { error = "The store cannot confirm delivery to the address of that order any more. Ask the customer for a new address." };

        var draft = _drafts.GetOrCreate(ctx.TenantId, ctx.ConversationId, uid);
        draft.SetShipping(new DraftShipping(name, phone, address, null), DateTime.UtcNow);
        ctx.DraftTouched = true;
        return new
        {
            ok = true, copiedFromOrder = order.Number, recipientName = name,
            note = "The recipient's phone and address were copied from that order. You are not shown them: the system displays them in the order summary under your reply. " +
                   "Say the details are those of the earlier order and ask the customer to check them in the summary.",
            draft = await DraftStateAsync(ctx, uid, draft, ct),
        };
    }
}
