using System.Text.RegularExpressions;

namespace Ecom.Api.Ai;

/// <summary>
/// Decides, without any model, whether a customer's message is a clear "yes, place this order".
/// A wrong "no" only costs one more message; a wrong "yes" would place an order nobody asked for, so the rules are strict:
/// the message must be short, contain a clear confirmation word, and consist ONLY of confirmation or polite filler words.
/// Anything that looks like a question, a refusal or a change request is rejected.
/// </summary>
public static class OrderConfirmation
{
    private const int MaxWords = 8;

    // "đã" (already), also when typed as "đ" + "a" + combining tilde. "dạ" (polite yes) starts with a plain d, so it is not caught.
    private static readonly Regex Already = new("đ(ã|a\u0303)", RegexOptions.Compiled);

    // Words are compared without diacritics (see ProductMatcher.Normalize), so "đặt" and "dat" are the same word.
    private static readonly HashSet<string> Confirm = new(
        ("ok oke okay okie yes yep yeah confirm chot dat vang da duoc dc ung uh um dong xac").Split(' '));

    // Polite or natural filler that may surround a confirmation. It never confirms anything on its own.
    private static readonly HashSet<string> Filler = new(
        ("nhe nha a ah ha di ngay luon len roi minh em toi shop giup nhan y hang don please pls thanks thank cam on nhi nua vay").Split(' '));

    // Any of these means refusal, hesitation or a change: never a confirmation. Includes "thoi" (thôi) and "sai"/"nham" (wrong).
    private static readonly HashSet<string> Block = new(
        ("khong ko k chua huy sua doi thay them bot bo khoan thoi sai nham no nope wait stop cancel change hoi sao bao nhieu may khi nao dau").Split(' '));

    public static bool IsAffirmative(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        var raw = message.Trim().ToLowerInvariant();
        if (raw.Contains('?')) return false;                    // a question is not a confirmation
        if (raw.Contains("đừng")) return false;                 // "don't": checked before diacritics disappear (it folds to the same letters as "đúng")
        if (Already.IsMatch(raw)) return false;                 // "already" (đã đặt rồi) folds to the same letters as the polite "dạ"

        raw = raw.Replace("đúng", "ok");                        // "đúng rồi" = "that's right"

        var tokens = ProductMatcher.Normalize(raw).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Length > MaxWords) return false;
        if (tokens.Any(Block.Contains)) return false;

        // "xac nhan" and "dong y" need both words; "xac"/"dong" alone are not a confirmation.
        var padded = " " + string.Join(' ', tokens) + " ";
        var strong = tokens.Any(t => t is "ok" or "oke" or "okay" or "okie" or "yes" or "yep" or "yeah" or "confirm" or "chot" or "dat" or "vang" or "da" or "duoc" or "dc" or "ung" or "uh" or "um")
                     || padded.Contains(" xac nhan ", StringComparison.Ordinal)
                     || padded.Contains(" dong y ", StringComparison.Ordinal);
        if (!strong) return false;

        return tokens.All(t => Confirm.Contains(t) || Filler.Contains(t));
    }
}
