using System.Globalization;
using System.Text;

namespace Ecom.Api.Ai;

/// <summary>
/// Keyword matching for the assistant's product search, tuned for Vietnamese catalogues.
/// Shoppers write without diacritics ("ao thun"), in English ("dress"), or describe an occasion ("đi phỏng vấn"),
/// while product names are short. So matching ignores diacritics, drops filler words, adds a few synonyms and looks at the
/// name, category, variant names (colours, sizes) and description, in that order of importance.
/// Pure functions: no database, easy to unit test.
/// </summary>
public static class ProductMatcher
{
    public sealed record Doc(string Name, string? Category, string? Description, IReadOnlyList<string> VariantNames);

    private static readonly Dictionary<char, char> Fold = BuildFold();

    private static Dictionary<char, char> BuildFold()
    {
        var map = new Dictionary<char, char>();
        void Add(string chars, char to) { foreach (var c in chars) map[c] = to; }
        Add("àáạảãâầấậẩẫăằắặẳẵ", 'a');
        Add("èéẹẻẽêềếệểễ", 'e');
        Add("ìíịỉĩ", 'i');
        Add("òóọỏõôồốộổỗơờớợởỡ", 'o');
        Add("ùúụủũưừứựửữ", 'u');
        Add("ỳýỵỷỹ", 'y');
        Add("đ", 'd');
        return map;
    }

    /// <summary>Lower case, no diacritics (đ becomes d), letters and digits only, single spaces.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        var lastSpace = true;
        foreach (var raw in text)
        {
            var c = char.ToLowerInvariant(raw);
            if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue; // accents of decomposed text
            if (Fold.TryGetValue(c, out var folded)) c = folded;
            if (char.IsLetterOrDigit(c)) { sb.Append(c); lastSpace = false; }
            else if (!lastSpace) { sb.Append(' '); lastSpace = true; }
        }
        return sb.ToString().Trim();
    }

    private static string[] Words(string? text) =>
        Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // Filler words (already normalized). Words that are also product words are NOT listed: "vay" (váy), "may" (máy), "dep" (dép/đẹp), "qua" (quà).
    private static readonly HashSet<string> Stop = new(
        ("shop oi a ah nhe nha nhi ha co khong ko k hong ban mua cho minh toi em anh chi can muon tim kiem mot bo do va la nao gi gia " +
         "tam khoang duoi tren cua cac nhung voi de di duoc thi ma hay rat cai chiec mon size van goi giup xem hoi vnd dong nghin ngan " +
         "trieu re nhat con hang bao nhieu tien thoi the an for i you have need want looking under below about around with and or " +
         "please is are there any me my of to in on at what which how much price cost sell buy store can could would a").Split(' '));

    // English (and a few Vietnamese) words mapped to the words used in a Vietnamese catalogue.
    private static readonly Dictionary<string, string> Synonyms = new()
    {
        ["dress"] = "dam vay", ["dresses"] = "dam vay", ["gown"] = "dam", ["skirt"] = "vay",
        ["shirt"] = "ao so mi", ["shirts"] = "ao so mi", ["tshirt"] = "ao thun", ["tee"] = "ao thun", ["top"] = "ao", ["blouse"] = "ao",
        ["jacket"] = "ao khoac", ["coat"] = "ao khoac", ["pants"] = "quan", ["trousers"] = "quan", ["jeans"] = "quan", ["shorts"] = "quan short",
        ["shoe"] = "giay", ["shoes"] = "giay", ["sneaker"] = "giay", ["sneakers"] = "giay", ["footwear"] = "giay",
        ["sandal"] = "sandal dep", ["sandals"] = "sandal dep", ["slippers"] = "dep",
        ["bag"] = "tui", ["bags"] = "tui", ["handbag"] = "tui", ["purse"] = "tui", ["tote"] = "tui", ["wallet"] = "vi", ["belt"] = "that lung",
        ["hat"] = "non", ["scarf"] = "khan", ["sunglasses"] = "kinh", ["glasses"] = "kinh",
        ["gift"] = "qua", ["gifts"] = "qua", ["present"] = "qua", ["wedding"] = "tiec cuoi", ["party"] = "tiec", ["beach"] = "bien",
        ["interview"] = "cong so", ["office"] = "cong so", ["work"] = "lam", ["school"] = "hoc",
        ["headphones"] = "tai nghe", ["earphones"] = "tai nghe", ["earbuds"] = "tai nghe", ["headset"] = "tai nghe",
        ["charger"] = "sac", ["cable"] = "cap", ["case"] = "op lung", ["phone"] = "dien thoai", ["speaker"] = "loa", ["lamp"] = "den",
        ["kettle"] = "am dun", ["bottle"] = "binh", ["blender"] = "may xay", ["fryer"] = "noi chien", ["waterproof"] = "chong nuoc",
    };

    // Short phrases that stand for an occasion or a need.
    private static readonly (string Phrase, string Extra)[] Phrases =
    {
        ("phong van", "cong so lich su"), ("di lam", "cong so"), ("van phong", "cong so"), ("du tiec", "tiec"), ("hop mat", "tiec"),
        ("sinh nhat", "qua tang"), ("qua tang", "qua tang"), ("di bien", "bien"), ("gia dung", "gia dung"),
        ("mau sang", "trang kem pastel nude be champagne nhat"),
    };

    private static bool IsPriceLike(string w)
    {
        if (w.All(char.IsDigit)) return w.Length >= 4;                                  // 500000
        var digits = new string(w.TakeWhile(char.IsDigit).ToArray());
        var unit = w[digits.Length..];
        return digits.Length > 0 && unit is "k" or "d" or "tr" or "trieu" or "vnd" or "ngan" or "nghin";   // 400k, 1tr, 500d
    }

    /// <summary>
    /// The words to look for: filler removed, synonyms added, and occasion phrases replaced by the words a catalogue uses for them.
    /// A recognised phrase replaces its own words ("dự tiệc" becomes "tiệc", so "dự" no longer hits "du lịch").
    /// Empty means "browse everything".
    /// </summary>
    public static IReadOnlyList<string> Tokens(string? query)
    {
        var norm = Normalize(query);
        if (norm.Length == 0) return Array.Empty<string>();
        var words = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>();
        void Add(string w) { if (w.Length >= 2 && !result.Contains(w)) result.Add(w); }

        var consumed = new bool[words.Length];
        foreach (var (phrase, extra) in Phrases)
        {
            var parts = phrase.Split(' ');
            for (var i = 0; i + parts.Length <= words.Length; i++)
            {
                var hit = true;
                for (var k = 0; k < parts.Length && hit; k++) hit = words[i + k] == parts[k];
                if (!hit) continue;
                for (var k = 0; k < parts.Length; k++) consumed[i + k] = true;
                foreach (var e in extra.Split(' ')) Add(e);
            }
        }

        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (consumed[i] || Stop.Contains(w) || IsPriceLike(w)) continue;
            Add(w);
            if (Synonyms.TryGetValue(w, out var more)) foreach (var e in more.Split(' ')) Add(e);
        }
        return result;
    }

    private static bool Has(string[] words, string token)
    {
        foreach (var w in words)
        {
            if (w == token) return true;
            if (token.Length >= 4 && w.Length >= 4 && (w.StartsWith(token, StringComparison.Ordinal) || token.StartsWith(w, StringComparison.Ordinal))) return true;
        }
        return false;
    }

    /// <summary>0 means no match. Name hits count most, then category, variant names (colours, sizes) and the description.</summary>
    public static int Score(Doc doc, IReadOnlyList<string> tokens, string phrase = "")
    {
        if (tokens.Count == 0) return 1;
        var name = Words(doc.Name);
        var category = Words(doc.Category);
        var variants = doc.VariantNames.SelectMany(Words).ToArray();
        var description = Words(doc.Description);

        int score = 0, matched = 0;
        foreach (var t in tokens)
        {
            var best = Has(name, t) ? 6 : Has(category, t) ? 4 : Has(variants, t) ? 3 : Has(description, t) ? 1 : 0;
            if (best > 0) { score += best; matched++; }
        }
        if (matched == 0) return 0;
        score += matched * 2;                                   // reward products that fit several of the words

        var normName = string.Join(' ', name);
        if (tokens.Count >= 2 && phrase.Length > 0 && normName.Contains(phrase, StringComparison.Ordinal)) score += 10;
        for (var i = 0; i + 1 < tokens.Count; i++)
            if (normName.Contains(tokens[i] + " " + tokens[i + 1], StringComparison.Ordinal)) score += 3;
        return score;
    }
}
