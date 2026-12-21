using System.Text.RegularExpressions;

namespace Ecom.Api.Ai;

/// <summary>
/// A cheap, deterministic check for "the customer wrote English". The catalogue and every tool result are in Vietnamese, and the small model
/// then answers in Vietnamese even when told to use the customer's language, so the server adds an explicit reminder to the prompt.
/// It errs on the side of "not English" (a wrong "English" would make a Vietnamese customer read English):
/// no Vietnamese letters, no common Vietnamese words typed without diacritics, and at least two distinctive English function words.
/// </summary>
public static class ReplyLanguage
{
    // Function words that Vietnamese shop talk does not borrow. Ambiguous ones are left out on purpose:
    // "a", "to", "can", "me", "it", "my" (Vietnamese words without diacritics), "size", "order", "ship" (borrowed), "hi", "hello", "hey" (greetings in any language).
    private static readonly HashSet<string> English = new(
        ("the is are was were you your what how when where which who why would could should will have has had want need like please thanks thank much many does did this that these those with for and not from do i we").Split(' '));

    // Common Vietnamese words written without diacritics. One of them means "not English".
    // Words that are also names or place names ("Ho Chi Minh City", "Minh Anh", "Em", "Co") are left out: an English order often contains them.
    // Those that remain ("Nha Trang", "Quan 1", "Cho Lon") are ignored when they are capitalised in the middle of a sentence (see LooksLikeAName).
    private static readonly HashSet<string> Vietnamese = new(
        ("khong ko shop cho mua ao quan giay nhe nha bao nhieu gia ngay hang toi duoc khi nao dau sao vay nhi roi di tai").Split(' '));

    private static readonly Regex Letters = new("[A-Za-z']+", RegexOptions.Compiled);

    private enum Kind { Neutral, English, Vietnamese }

    private static Kind Classify(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return Kind.Neutral;
        foreach (var c in message)
            if (c > 0x7F) return Kind.Vietnamese;                       // any non-ASCII letter (Vietnamese diacritics, other scripts)

        var english = new HashSet<string>();
        foreach (Match m in Letters.Matches(message))
        {
            var raw = m.Value.Trim('\'');
            if (raw.Length == 0) continue;
            var word = raw.ToLowerInvariant();
            if (Vietnamese.Contains(word) && !LooksLikeAName(message, m.Index, raw)) return Kind.Vietnamese;
            if (English.Contains(word)) english.Add(word);
        }
        return english.Count >= 2 ? Kind.English : Kind.Neutral;
    }

    /// <summary>
    /// "Nha Trang", "Quan 1", "Cho Lon", "Gia Lai": a capitalised word in the middle of a sentence is a place or a person, not Vietnamese chat.
    /// The first word of a sentence and words written in capitals ("KHONG") still count as words.
    /// </summary>
    private static bool LooksLikeAName(string message, int index, string word)
    {
        if (!char.IsUpper(word[0])) return false;
        if (word.Length > 1 && word.Skip(1).All(char.IsUpper)) return false;
        for (var i = index - 1; i >= 0; i--)
        {
            var c = message[i];
            if (c == '\n') return false;                                   // a new line starts a new sentence
            if (char.IsWhiteSpace(c)) continue;
            return c is not ('.' or '?' or '!' or ':');
        }
        return false;                                                      // the first word of the message
    }

    /// <summary>
    /// "English" when the customer is writing English, otherwise null (the default: the customer's language, Vietnamese).
    /// A short neutral message ("ok", "yes, please confirm", a phone number) takes the language of the customer's most recent
    /// message that does show one; <paramref name="earlierMessages"/> are the customer's earlier messages, newest first.
    /// </summary>
    public static string? Detect(string? message, IEnumerable<string>? earlierMessages = null)
    {
        var kind = Classify(message);
        if (kind == Kind.Neutral && earlierMessages is not null)
            foreach (var earlier in earlierMessages)
            {
                kind = Classify(earlier);
                if (kind != Kind.Neutral) break;
            }
        return kind == Kind.English ? "English" : null;
    }
}
