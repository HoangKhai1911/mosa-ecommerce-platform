using System.Text.RegularExpressions;

namespace Ecom.Api.Ai;

/// <summary>
/// Decides, on the server, whether the customer really asked to empty the WHOLE cart. The model may call clear_my_cart, but the cart is only
/// emptied when the customer's own words say so: a confused or manipulated model cannot wipe a cart on its own, and "xóa áo thun khỏi giỏ"
/// (drop one product) is not an order to empty it.
/// </summary>
public static class CartIntent
{
    // All patterns run on text without diacritics (see ProductMatcher.Normalize): "dọn", "don" and "DỌN" are the same word.
    private const string Cart = @"(gio hang|gio|cart|basket)";
    private const string AllWord = @"(het|sach|dep|toan bo|tat ca|all|everything|whole|entire)";
    private const string Filler = @"(het|sach|dep|toan bo|tat ca|all|everything|whole|entire|my|the|your)";
    private const string Verb = @"(xoa|don|lam trong|bo|remove|delete|clear|empty|wipe)";

    // "dọn sạch giỏ hàng", "xóa giỏ hàng", "clear my cart", "làm trống giỏ": the verb, optional filler such as "hết"/"my", then the cart.
    private static readonly Regex Direct = new($@"\b{Verb}( {Filler})* {Cart}\b", RegexOptions.Compiled);
    // "xóa tất cả sản phẩm trong giỏ hàng": the verb with an "all" word, and the cart somewhere in the message.
    private static readonly Regex VerbAll = new($@"\b{Verb} {AllWord}\b", RegexOptions.Compiled);
    private static readonly Regex CartWord = new($@"\b{Cart}\b", RegexOptions.Compiled);
    private static readonly Regex AnyVerb = new($@"\b{Verb}\b", RegexOptions.Compiled);
    private static readonly string[] Refusals = { "đừng", "khoan", "thôi", "chưa", "don't", "don’t", "dont", "do not", "not now" };

    /// <summary>
    /// True when <paramref name="message"/> asks to empty the cart, or answers the assistant's own question about it
    /// (<paramref name="previousAssistantText"/>) with a clearing word or a plain "ok"/"đồng ý".
    /// </summary>
    public static bool WantsClear(string? message, string? previousAssistantText = null)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        var raw = message.Trim().ToLowerInvariant();
        if (Refusals.Any(r => raw.Contains(r, StringComparison.Ordinal))) return false;

        var text = ProductMatcher.Normalize(message);
        if (Direct.IsMatch(text) || (VerbAll.IsMatch(text) && CartWord.IsMatch(text))) return true;

        // "xóa hết đi" or "ok" right after "Bạn muốn xóa toàn bộ giỏ hàng chứ?"
        return AskedAboutClearing(previousAssistantText) && (AnyVerb.IsMatch(text) || OrderConfirmation.IsAffirmative(message));
    }

    /// <summary>True when the assistant's previous message offered or asked to empty the cart.</summary>
    public static bool AskedAboutClearing(string? assistantText)
    {
        if (string.IsNullOrWhiteSpace(assistantText)) return false;
        var text = ProductMatcher.Normalize(ProductCards.Strip(assistantText));
        return Direct.IsMatch(text) || (VerbAll.IsMatch(text) && CartWord.IsMatch(text));
    }
}
