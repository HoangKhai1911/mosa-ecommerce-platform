using Ecom.Api.Ai;
using Xunit;

namespace Ecom.Tests.Unit;

public class ProductMatcherTests
{
    private static ProductMatcher.Doc Doc(string name, string? category = null, string? description = null, params string[] variants) =>
        new(name, category, description, variants);

    private static int Match(ProductMatcher.Doc d, string query) =>
        ProductMatcher.Score(d, ProductMatcher.Tokens(query), ProductMatcher.Normalize(query));

    [Fact]
    public void Normalize_drops_diacritics_case_and_punctuation()
    {
        Assert.Equal("ao thun den dam", ProductMatcher.Normalize("Áo THUN, đen — Đầm!"));
        Assert.Equal("ao", ProductMatcher.Normalize("a\u0301o")); // decomposed accent marks are ignored
        Assert.Equal("", ProductMatcher.Normalize("  "));
        Assert.Equal("", ProductMatcher.Normalize(null));
    }

    [Fact]
    public void Tokens_drop_filler_and_prices_but_keep_product_words()
    {
        var t = ProductMatcher.Tokens("shop ơi có váy nào mặc đi biển mát mát ko, tầm 400k thôi");
        Assert.Contains("vay", t);
        Assert.Contains("bien", t);
        Assert.DoesNotContain("shop", t);
        Assert.DoesNotContain("ko", t);
        Assert.DoesNotContain("400k", t);
    }

    [Fact]
    public void Tokens_translate_english_and_expand_occasions()
    {
        var wedding = ProductMatcher.Tokens("Do you have a dress for a wedding, under 700k?");
        Assert.Contains("dam", wedding);
        Assert.Contains("vay", wedding);
        Assert.Contains("tiec", wedding);

        var interview = ProductMatcher.Tokens("đi phỏng vấn xin việc");
        Assert.Contains("cong", interview);
        Assert.Contains("so", interview);

        Assert.Empty(ProductMatcher.Tokens("   "));
        Assert.Contains("29", ProductMatcher.Tokens("quần size 29"));   // small numbers are sizes, not prices
    }

    [Fact]
    public void Cable_is_not_confused_with_the_english_word_cap()
    {
        var t = ProductMatcher.Tokens("cáp sạc");
        Assert.Contains("cap", t);
        Assert.DoesNotContain("non", t);
    }

    [Fact]
    public void Matches_without_diacritics_and_in_english()
    {
        var dress = Doc("Đầm dự tiệc cổ vuông", "Váy & đầm", "Sang trọng khi đi tiệc cưới.");
        Assert.True(Match(dress, "dam du tiec") > 0);
        Assert.True(Match(dress, "dress for a wedding") > 0);
        Assert.Equal(0, Match(dress, "tai nghe bluetooth"));
    }

    [Fact]
    public void Description_category_and_variant_names_are_searched_not_only_the_name()
    {
        var swim = Doc("Quần short kaki", "Quần nam", "Khô nhanh. Hợp đi biển, du lịch.", "Be / M", "Xanh navy / L");
        Assert.True(Match(swim, "đi biển") > 0);          // description
        Assert.True(Match(swim, "quần nam") > 0);         // category
        Assert.True(Match(swim, "xanh navy") > 0);        // variant (colour)
        Assert.Equal(0, Match(swim, "váy hoa"));
    }

    [Fact]
    public void A_name_match_outranks_a_description_match()
    {
        var byName = Doc("Áo thun nữ", null, "Mềm mát.");
        var byDescription = Doc("Váy hoa", null, "Hợp mặc cùng áo thun trắng.");
        Assert.True(Match(byName, "áo thun") > Match(byDescription, "áo thun"));
        Assert.True(Match(byDescription, "áo thun") > 0);
    }

    [Fact]
    public void Products_matching_more_of_the_words_rank_higher()
    {
        var both = Doc("Áo sơ mi linen công sở");
        var one = Doc("Áo thun cotton");
        Assert.True(Match(both, "áo sơ mi công sở") > Match(one, "áo sơ mi công sở"));
    }

    [Fact]
    public void Light_colours_expand_to_pale_colour_words()
    {
        var t = ProductMatcher.Tokens("trang phục màu sáng");
        Assert.Contains("trang", t);
        Assert.Contains("pastel", t);
        var shirt = Doc("Áo hai dây lụa", null, null, "Hồng pastel / S", "Đen / M");
        Assert.True(Match(shirt, "màu sáng") > 0);
    }

    [Fact]
    public void An_occasion_phrase_replaces_its_own_words()
    {
        var t = ProductMatcher.Tokens("đầm dự tiệc");
        Assert.Contains("tiec", t);
        Assert.Contains("dam", t);
        Assert.DoesNotContain("du", t);                    // "dự" must not hit "du lịch"
        var travel = Doc("Kính mát", null, "Hợp đi biển, du lịch.");
        Assert.Equal(0, Match(travel, "đầm dự tiệc"));

        var interview = ProductMatcher.Tokens("đi phỏng vấn");
        Assert.DoesNotContain("phong", interview);
        Assert.Contains("cong", interview);
    }

    [Fact]
    public void Gift_phrases_look_for_gift_and_give_words()
    {
        var t = ProductMatcher.Tokens("quà sinh nhật cho bạn gái");
        Assert.Contains("qua", t);
        Assert.Contains("tang", t);
        Assert.DoesNotContain("sinh", t);                  // "sinh" would hit "vệ sinh"
        var flowers = Doc("Bó hoa hồng sáp", null, "Hợp tặng sinh nhật, 8/3 và 20/10.");
        Assert.True(Match(flowers, "quà sinh nhật") > 0);
    }

    [Fact]
    public void An_empty_query_browses_everything()
    {
        Assert.Equal(1, ProductMatcher.Score(Doc("Anything"), ProductMatcher.Tokens("")));
    }
}
