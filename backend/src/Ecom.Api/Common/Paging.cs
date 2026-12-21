namespace Ecom.Api.Common;

public sealed record PageResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public static class Paging
{
    public static (int Page, int PageSize) Normalize(int? page, int? pageSize, int max = 50) =>
        (Math.Max(page ?? 1, 1), Math.Clamp(pageSize ?? 20, 1, max));

    /// <summary>Escapes LIKE wildcards so user input is matched literally (use with ESCAPE '\').</summary>
    public static string LikeContains(string input) =>
        "%" + input.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%";

    /// <summary>
    /// Collation used to compare names without caring about case or accents: "nguyen" finds "Nguyễn".
    /// SQL Server does not treat the Vietnamese letter đ as an accented d, so the column is also passed through
    /// <c>Replace("đ", "d")</c> (see <see cref="FoldedLike"/>) wherever a name is searched.
    /// </summary>
    public const string SearchCollation = "Latin1_General_100_CI_AI";

    /// <summary>LIKE pattern for an accent-insensitive "contains" search over a name column prepared as described above.</summary>
    public static string FoldedLike(string input) => LikeContains(Fold(input.Trim()));

    /// <summary>Removes accents (and turns đ into d) so what the person typed lines up with the folded column.</summary>
    public static string Fold(string input)
    {
        var decomposed = input.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch { 'đ' => 'd', 'Đ' => 'D', _ => ch });
        }
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }
}
