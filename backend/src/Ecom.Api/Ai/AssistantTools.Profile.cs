using System.Globalization;
using System.Text;
using Ecom.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Ai;

/// <summary>
/// What the assistant may know about the signed-in customer so that it can speak to them personally: their name, VIP tier and points,
/// and what they bought lately (so it can favour the same kinds of items, sizes and colours). Only the customer's OWN records of THIS
/// store, read with the tenant and user that the server took from the token. No phone number, no address, no payment data.
/// </summary>
public sealed partial class AssistantTools
{
    public sealed record ProfileLine(string Product, string Variant, int Quantity);
    public sealed record ProfileOrder(string Number, OrderStatus Status, DateTime PlacedAt, IReadOnlyList<ProfileLine> Lines);
    public sealed record ProfileFacts(
        string FullName, int DeliveredOrders, IReadOnlyList<ProfileOrder> Recent,
        bool LoyaltyOn, string? Tier, long Points, long PointValueVnd, string? NextTier, long NextTierRemainingVnd);

    private sealed record ProfileBasics(string FullName, int Delivered, List<ProfileOrder> Orders);

    private const int ProfileMaxOrders = 3;
    private const int ProfileMaxLines = 6;

    /// <summary>The "about this customer" block of the system prompt, or null for a guest or a customer without an account in this store.</summary>
    public async Task<string?> ProfileContextAsync(ToolContext ctx, bool firstTurn, CancellationToken ct)
    {
        if (ctx.CustomerUserId is not { } uid) return null;
        var facts = await LoadProfileAsync(ctx.TenantId, uid, ct);
        return facts is null ? null : DescribeProfile(facts, firstTurn);
    }

    private async Task<ProfileFacts?> LoadProfileAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        var basics = await _db.InTenantAsync<ProfileBasics?>(tenantId, async db =>
        {
            var acc = await db.CustomerAccounts.AsNoTracking()
                .Where(a => a.UserId == userId && a.TenantId == tenantId)
                .Select(a => new { a.Id, a.FullName }).FirstOrDefaultAsync(ct);
            if (acc is null) return null;
            var delivered = await db.Orders.CountAsync(o => o.CustomerAccountId == acc.Id && o.Status == OrderStatus.Delivered, ct);
            var recent = await db.Orders.AsNoTracking()
                .Where(o => o.CustomerAccountId == acc.Id && o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded)
                .OrderByDescending(o => o.CreatedAt).Take(ProfileMaxOrders)
                .Select(o => new { o.Number, o.Status, o.CreatedAt, Items = o.Items.Select(i => new { i.ProductName, i.VariantName, i.Quantity }).ToList() })
                .ToListAsync(ct);
            var orders = recent.Select(o => new ProfileOrder(o.Number, o.Status, o.CreatedAt,
                o.Items.Select(i => new ProfileLine(i.ProductName, i.VariantName, i.Quantity)).ToList())).ToList();
            return new ProfileBasics(acc.FullName, delivered, orders);
        }, ct);
        if (basics is null) return null;

        bool on = false; string? tier = null, next = null; long points = 0, pointValue = 0, remaining = 0;
        try
        {
            var l = await _loyalty.GetMineAsync(tenantId, userId, ct);
            if (l.ProgramEnabled)
            {
                on = true; tier = l.TierName; points = l.PointsBalance; pointValue = l.PointValueVnd;
                if (l.NextTier is not null) { next = l.NextTier.Name; remaining = l.NextTier.RemainingSpendVnd; }
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { /* the profile is a nicety: carry on without the loyalty part */ }

        return new ProfileFacts(basics.FullName, basics.Delivered, basics.Orders, on, tier, points, pointValue, next, remaining);
    }

    /// <summary>In a Vietnamese full name the given name is the last word ("Nguyễn Văn An" is addressed as "An").</summary>
    public static string GivenName(string? fullName)
    {
        var words = (fullName ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? "" : words[^1];
    }

    /// <summary>Pure text builder (unit-tested): the facts plus the rules for using them.</summary>
    public static string DescribeProfile(ProfileFacts f, bool firstTurn)
    {
        var inv = CultureInfo.InvariantCulture;
        var given = GivenName(f.FullName);
        var sb = new StringBuilder();
        sb.AppendLine("About the signed-in customer (from this store's own records; for you only. Use it to be personal and relevant. Never recite it as a list, never read out a phone number or an address, and never say you are reading a record):");
        if (!string.IsNullOrEmpty(given)) sb.AppendLine($"- Name: {f.FullName.Trim()} (given name: {given}).");
        sb.AppendLine(f.DeliveredOrders > 0
            ? $"- Returning customer: {f.DeliveredOrders} delivered order(s) so far."
            : "- No delivered order yet: a new or first-time customer.");
        var lines = 0;
        foreach (var o in f.Recent)
        {
            if (lines >= ProfileMaxLines) break;
            var parts = new List<string>();
            foreach (var l in o.Lines)
            {
                if (lines >= ProfileMaxLines) break;
                var variant = string.IsNullOrWhiteSpace(l.Variant) ? "" : $" ({l.Variant.Trim()})";
                parts.Add($"{l.Product.Trim()}{variant} x{l.Quantity}");
                lines++;
            }
            if (parts.Count > 0) sb.AppendLine($"- Order {o.Number} on {o.PlacedAt.ToString("dd/MM/yyyy", inv)} ({o.Status.ToString().ToLowerInvariant()}): {string.Join("; ", parts)}.");
        }
        if (f.LoyaltyOn)
        {
            var tier = string.IsNullOrWhiteSpace(f.Tier) ? "no tier yet" : $"tier {f.Tier}";
            var value = f.PointValueVnd > 0 ? $" (1 point = {f.PointValueVnd.ToString(inv)} VND)" : "";
            var nextText = f.NextTier is null ? "" : $"; {f.NextTierRemainingVnd.ToString(inv)} VND more spend reaches tier {f.NextTier}";
            sb.AppendLine($"- Loyalty: {tier}, {f.Points.ToString(inv)} points{value}{nextText}.");
        }
        sb.AppendLine("Personal touch rules:");
        sb.AppendLine(firstTurn
            ? "- This is the customer's first message in this chat: begin your reply with a short greeting by name (for example \"Chào An,\"), then answer the question. Do not make the greeting longer than a few words."
            : "- You have already greeted the customer: do not greet by name again. Use the name at most once more, only when it feels natural.");
        sb.AppendLine("- Address the customer as \"bạn\" in Vietnamese, with the given name when you greet; in English use the given name. If the name looks like a nickname or is not a person's name, just say \"bạn\".");
        sb.AppendLine("- When you recommend products, favour the kinds of items, brands, colours and sizes in their past orders and say so in a few words (for example \"lần trước bạn chọn size L\"). Never assume the same size or colour is wanted now: ask or offer it as an option.");
        sb.AppendLine("- Mention the tier or points only when they help: the customer asks, is about to order, or is close to the next tier. Never push or repeat it.");
        sb.AppendLine("- For a new customer, welcome them warmly and do not invent a history. State nothing about the customer that is not in this section or in a tool result.");
        return sb.ToString();
    }
}
