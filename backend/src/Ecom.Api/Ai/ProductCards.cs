using System.Text.RegularExpressions;

namespace Ecom.Api.Ai;

/// <summary>
/// Product cards under an assistant reply. When the assistant has shown products in a turn, the SERVER (never the model) appends a last
/// line "[[products:slug-a,slug-b]]" for the products the reply actually talks about. The chat window removes that line, loads the
/// products of the store with those slugs and draws a card for each: picture, name, price, brand and a link to the product page.
/// A slug that is not an Active product of the store simply gets no card, so a made-up slug can never show anything.
/// </summary>
public static class ProductCards
{
    public const int MaxCards = 4;
    private static readonly Regex Line = new(@"\[\[products:[^\]]*\]\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SlugShape = new(@"^[a-z0-9][a-z0-9-]{0,99}$", RegexOptions.Compiled);

    /// <summary>Removes any card line from text (the model must not write one, and old ones must not reach the model again).</summary>
    public static string Strip(string? text) => string.IsNullOrEmpty(text) ? "" : Line.Replace(text, "").Trim();

    /// <summary>
    /// The card line for the shown products that the reply mentions by name, or null. A product counts as mentioned when its whole
    /// name appears, or (for names of two words or more) at least 70% of its words do, so "Áo thun Basic" matches "Áo thun nam Basic cotton".
    /// </summary>
    public static string? Build(IReadOnlyList<(string Slug, string Name)> shown, string? reply)
    {
        if (shown.Count == 0 || string.IsNullOrWhiteSpace(reply)) return null;
        var text = " " + ProductMatcher.Normalize(reply) + " ";
        var hits = new List<string>();
        foreach (var (slug, name) in shown)
        {
            if (!SlugShape.IsMatch(slug) || hits.Contains(slug)) continue;
            var words = ProductMatcher.Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            var whole = text.Contains(" " + string.Join(' ', words) + " ", StringComparison.Ordinal);
            var present = words.Count(w => text.Contains(" " + w + " ", StringComparison.Ordinal));
            if (whole || (words.Length >= 2 && present >= Math.Ceiling(words.Length * 0.7))) hits.Add(slug);
            if (hits.Count == MaxCards) break;
        }
        return hits.Count == 0 ? null : "[[products:" + string.Join(',', hits) + "]]";
    }
}
