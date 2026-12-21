using Ecom.Api.Data;
using Xunit;

namespace Ecom.Tests.Unit;

public class CatalogJsonTests
{
    private static readonly string[] Header = { "product_name", "description", "status", "sku", "variant_name", "price_vnd", "compare_at_price_vnd", "weight_grams" };

    [Fact]
    public void Flattens_products_and_collects_stock()
    {
        var p = CatalogJson.Parse("""
            {"products":[{"name":"Tee","description":"Nice","variants":[
              {"sku":"T-M","name":"M","priceVnd":199000,"compareAtPriceVnd":249000,"weightGrams":200,"stock":5},
              {"sku":"T-L","name":"L","priceVnd":199000}]}]}
            """, Header);
        Assert.Null(p.Error);
        Assert.Equal(3, p.Table!.Count);
        Assert.Equal(new[] { "Tee", "Nice", "", "T-M", "M", "199000", "249000", "200" }, p.Table[1]);
        Assert.Equal(5, p.Stock["t-m"]);
        Assert.False(p.Stock.ContainsKey("T-L"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"items\":[]}")]
    [InlineData("{\"products\":[]}")]
    [InlineData("{\"products\":[{\"name\":\"X\",\"variants\":[]}]}")]
    [InlineData("{\"products\":[{\"name\":\"X\",\"variants\":[{\"sku\":\"A\",\"name\":\"a\",\"priceVnd\":1,\"stock\":-1}]}]}")]
    public void Rejects_bad_files(string json)
    {
        var p = CatalogJson.Parse(json, Header);
        Assert.NotNull(p.Error);
        Assert.Null(p.Table);
    }

    [Fact]
    public void Passes_the_category_on_only_when_the_header_has_that_column()
    {
        const string json = """{"products":[{"name":"Tee","category":"Áo nam","variants":[{"sku":"T-M","name":"M","priceVnd":1}]}]}""";
        var withCategory = CatalogJson.Parse(json, Header.Append("category").ToArray());
        Assert.Null(withCategory.Error);
        Assert.Equal(9, withCategory.Table![1].Count);
        Assert.Equal("Áo nam", withCategory.Table[1][8]);

        var without = CatalogJson.Parse(json, Header);
        Assert.Equal(8, without.Table![1].Count);   // callers that do not know the column are not affected
    }

    [Fact]
    public void Accepts_a_bare_array()
    {
        var p = CatalogJson.Parse("""[{"name":"A","variants":[{"sku":"A1","name":"x","priceVnd":1}]}]""", Header);
        Assert.Null(p.Error);
    }
}
