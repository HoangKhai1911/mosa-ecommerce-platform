using Ecom.Api.Common;
using Xunit;

namespace Ecom.Tests.Unit;

public class SearchFoldingTests
{
    [Theory]
    [InlineData("Nguyễn Văn Đạt", "Nguyen Van Dat")]
    [InlineData("đặng thị hương", "dang thi huong")]
    [InlineData("Áo thun Nam", "Ao thun Nam")]
    [InlineData("Trần Hữu Phước", "Tran Huu Phuoc")]
    [InlineData("plain ASCII 123", "plain ASCII 123")]
    public void Accents_and_the_letter_d_with_stroke_are_removed(string input, string folded) =>
        Assert.Equal(folded, Paging.Fold(input));

    [Fact]
    public void Decomposed_input_is_folded_the_same_way()
    {
        var decomposed = "Nguyễn".Normalize(System.Text.NormalizationForm.FormD);   // e + circumflex + tilde
        Assert.Equal("Nguyen", Paging.Fold(decomposed));
    }

    [Fact]
    public void The_pattern_is_folded_trimmed_and_still_escapes_wildcards()
    {
        Assert.Equal("%nguyen%", Paging.FoldedLike("  Nguyễn ".ToLowerInvariant()));
        Assert.Equal("%50\\%%", Paging.FoldedLike("50%"));
        Assert.Equal("%a\\_b%", Paging.FoldedLike("a_b"));
    }
}
