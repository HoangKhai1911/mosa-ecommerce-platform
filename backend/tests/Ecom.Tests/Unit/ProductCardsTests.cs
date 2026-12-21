using Ecom.Api.Ai;
using Xunit;

namespace Ecom.Tests.Unit;

public sealed class ProductCardsTests
{
    private static readonly (string Slug, string Name)[] Shown =
    {
        ("ao-thun-nam-basic-cotton", "Áo thun nam Basic cotton"),
        ("quan-jean-slim", "Quần jean slim"),
        ("non-luoi-trai", "Nón lưỡi trai"),
    };

    [Fact]
    public void A_product_named_in_the_reply_gets_a_card_and_the_others_do_not()
    {
        var line = ProductCards.Build(Shown, "Mình gợi ý Áo thun nam Basic cotton giá 199.000đ, còn size M.");
        Assert.Equal("[[products:ao-thun-nam-basic-cotton]]", line);
    }

    [Fact]
    public void A_shortened_name_still_counts_and_accents_do_not_matter()
    {
        Assert.Equal("[[products:ao-thun-nam-basic-cotton]]", ProductCards.Build(Shown, "ao thun basic cotton nam rat hop voi ban"));
        Assert.Equal("[[products:quan-jean-slim,non-luoi-trai]]", ProductCards.Build(Shown, "Quần jean slim đi cùng nón lưỡi trai thì hợp."));
    }

    [Fact]
    public void A_single_shared_word_is_not_enough()
    {
        Assert.Null(ProductCards.Build(Shown, "Cửa hàng có nhiều áo đẹp lắm."));
        Assert.Null(ProductCards.Build(Shown, ""));
        Assert.Null(ProductCards.Build(Array.Empty<(string, string)>(), "Quần jean slim"));
    }

    [Fact]
    public void Cards_are_capped_and_slugs_with_odd_characters_are_ignored()
    {
        var many = Enumerable.Range(1, 9).Select(i => ($"sp-{i}", $"Sản phẩm số{i}")).ToArray();
        var reply = string.Join(", ", many.Select(m => m.Item2));
        var line = ProductCards.Build(many, reply)!;
        Assert.Equal(ProductCards.MaxCards, line.Split(',').Length);
        Assert.Null(ProductCards.Build(new[] { ("Bad]Slug", "Quần jean slim") }, "Quần jean slim"));
    }

    [Fact]
    public void A_card_line_written_by_the_model_is_removed()
    {
        Assert.Equal("Xin chào", ProductCards.Strip("Xin chào\n[[products:abc,def]]"));
        Assert.Equal("", ProductCards.Strip("[[PRODUCTS:abc]]"));
        Assert.Equal("Không có gì", ProductCards.Strip("Không có gì"));
    }
}
