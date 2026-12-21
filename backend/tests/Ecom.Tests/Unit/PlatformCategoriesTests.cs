using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public class PlatformCategoriesTests
{
    [Fact]
    public void Has_at_least_fifteen_unique_categories_with_clean_slugs()
    {
        var all = PlatformCategories.All;
        Assert.True(all.Count >= 15);
        Assert.Equal(all.Count, all.Select(c => c.Slug).Distinct().Count());
        Assert.Equal(all.Count, all.Select(c => c.Name).Distinct().Count());
        Assert.All(all, c => Assert.Equal(c.Slug, Slugs.From(c.Slug, 90)));   // stable, URL-safe
        Assert.Equal(all.Select(c => c.Slug), PlatformCategories.SlugList);
    }

    [Theory]
    [InlineData("ao-nam", "ao-nam")]
    [InlineData("Áo nam", "ao-nam")]
    [InlineData("  ÁO NAM ", "ao-nam")]
    [InlineData("Túi xách & ví", "tui-xach")]
    [InlineData("tui xach", "tui-xach")]
    [InlineData("Đồ chơi", "do-choi")]
    [InlineData("Nội thất & trang trí", "noi-that-va-trang-tri")]
    public void Finds_a_category_by_slug_or_name_ignoring_case_and_accents(string text, string slug) =>
        Assert.Equal(slug, PlatformCategories.Find(text)!.Slug);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Cocktail")]
    [InlineData("Đồ uống thường")]
    [InlineData("Món gà")]
    [InlineData("other")]
    public void Anything_else_is_not_a_platform_category(string? text) => Assert.Null(PlatformCategories.Find(text));

    [Fact]
    public void Names_and_slug_checks()
    {
        Assert.Equal("Áo nam", PlatformCategories.NameOf("ao-nam"));
        Assert.Null(PlatformCategories.NameOf("do-uong-thuong"));
        Assert.True(PlatformCategories.IsPlatformSlug("ao-nam"));
        Assert.False(PlatformCategories.IsPlatformSlug("noi-that-trang-tri"));   // an old spelling: found by Find, but not the platform slug
        Assert.False(PlatformCategories.IsPlatformSlug(null));
    }
}
