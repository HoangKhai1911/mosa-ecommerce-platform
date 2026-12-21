using Ecom.Api.Market;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>
/// The marketplace front page groups products by the platform's fixed categories across stores. The database may hold other data,
/// so every check looks only at the product names (they all contain a unique tag) created here.
/// </summary>
public sealed class MarketTests : IAsyncLifetime
{
    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly MarketService _market;
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];
    private readonly Guid _storeA = Guid.NewGuid(), _storeB = Guid.NewGuid(), _suspended = Guid.NewGuid(), _offList = Guid.NewGuid();
    private const string Cat = "ao-nam";                 // a platform category; stores name it differently below
    private const string OffListCat = "do-uong-thuong";  // not a platform category: its products are never listed

    public MarketTests() => _market = new MarketService(_db);

    private Guid[] AllStores => new[] { _storeA, _storeB, _suspended, _offList };

    public async Task InitializeAsync()
    {
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _storeA, Slug = $"a{_tag}", Name = "Store A", Status = TenantStatus.Active });
            ctx.Tenants.Add(new Tenant { Id = _storeB, Slug = $"b{_tag}", Name = "Store B", Status = TenantStatus.Active });
            ctx.Tenants.Add(new Tenant { Id = _suspended, Slug = $"s{_tag}", Name = "Store S", Status = TenantStatus.Suspended });
            ctx.Tenants.Add(new Tenant { Id = _offList, Slug = $"o{_tag}", Name = "Store O", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        // Two stores use the same platform category under different names; the suspended store's product must stay invisible,
        // and products without a category or with a category outside the platform list are never listed.
        await SeedAsync(_storeA, $"Shirt-{_tag}", ProductStatus.Active, Cat);
        await SeedAsync(_storeA, $"Hat-{_tag}", ProductStatus.Active, null);
        await SeedAsync(_storeA, $"Soda-{_tag}", ProductStatus.Active, OffListCat);
        await SeedAsync(_storeA, $"Draft-{_tag}", ProductStatus.Draft, Cat);
        await SeedAsync(_storeB, $"Jeans-{_tag}", ProductStatus.Active, Cat);
        await SeedAsync(_storeB, $"Jacket-{_tag}", ProductStatus.Active, Cat);
        await SeedAsync(_suspended, $"Hidden-{_tag}", ProductStatus.Active, Cat);
        await SeedAsync(_offList, $"Tea-{_tag}", ProductStatus.Active, OffListCat);
    }

    private Task SeedAsync(Guid tenant, string name, ProductStatus status, string? categorySlug) =>
        _db.InTenantAsync(tenant, async ctx =>
        {
            Guid? categoryId = null;
            if (categorySlug is not null)
            {
                var existing = await ctx.Categories.FirstOrDefaultAsync(c => c.Slug == categorySlug);
                if (existing is null)
                {
                    existing = new Category { TenantId = tenant, Name = tenant == _storeB ? "Clothing" : "Quan ao", Slug = categorySlug };
                    ctx.Categories.Add(existing);
                }
                categoryId = existing.Id;
            }
            var p = new Product { TenantId = tenant, CategoryId = categoryId, Name = name, Slug = name.ToLowerInvariant(), Status = status };
            p.Variants.Add(new Variant { TenantId = tenant, Sku = $"{name}-1", Name = "M", PriceVnd = 100_000 });
            ctx.Products.Add(p);
            return true;
        });

    public async Task DisposeAsync() =>
        await _db.InSystemAsync(async ctx =>
        {
            foreach (var t in AllStores)
            {
                await ctx.Variants.Where(x => x.TenantId == t).ExecuteDeleteAsync();
                await ctx.Products.Where(x => x.TenantId == t).ExecuteDeleteAsync();
                await ctx.Categories.Where(x => x.TenantId == t).ExecuteDeleteAsync();
                await ctx.Tenants.Where(x => x.Id == t).ExecuteDeleteAsync();
            }
            return true;
        });

    [IntegrationFact]
    public async Task Category_filter_merges_stores_and_hides_drafts_and_suspended_stores()
    {
        var page = await _market.ProductsAsync(_tag, Cat, null, 1, 50, default);
        var names = page.Items.Select(i => i.Name).ToHashSet();
        Assert.Equal(new[] { $"Shirt-{_tag}", $"Jeans-{_tag}", $"Jacket-{_tag}" }.OrderBy(x => x), names.OrderBy(x => x));
        Assert.Equal(3, page.Total);
        Assert.All(page.Items, i => Assert.Equal(Cat, i.CategorySlug));
        Assert.All(page.Items, i => Assert.Equal("Áo nam", i.CategoryName));   // the platform's name, not "Clothing" / "Quan ao"
        Assert.Contains(page.Items.Select(i => i.StoreSlug), s => s == $"a{_tag}");
        Assert.Contains(page.Items.Select(i => i.StoreSlug), s => s == $"b{_tag}");
    }

    [IntegrationFact]
    public async Task Products_outside_the_platform_categories_are_not_listed()
    {
        var all = await _market.ProductsAsync(_tag, null, null, 1, 50, default);
        Assert.Equal(3, all.Total);                                            // no Hat (no category), Soda / Tea (off-list category)
        Assert.DoesNotContain(all.Items, i => i.Name.StartsWith("Hat-") || i.Name.StartsWith("Soda-") || i.Name.StartsWith("Tea-"));

        var offList = await _market.ProductsAsync(_tag, OffListCat, null, 1, 50, default);
        Assert.Empty(offList.Items);
        var other = await _market.ProductsAsync(_tag, "other", null, 1, 50, default);
        Assert.Empty(other.Items);                                             // there is no "other" bucket any more
    }

    [IntegrationFact]
    public async Task Category_list_counts_only_platform_categories()
    {
        var cats = await _market.CategoriesAsync(_tag, default);   // search restricts the counts to this test's products
        var mine = Assert.Single(cats);
        Assert.Equal(Cat, mine.Slug);
        Assert.Equal(3, mine.ProductCount);
        Assert.Equal("Áo nam", mine.Name);
    }

    [IntegrationFact]
    public async Task Search_and_category_combine()
    {
        var onlyShirt = await _market.ProductsAsync($"Shirt-{_tag}", Cat, null, 1, 50, default);
        Assert.Equal($"Shirt-{_tag}", Assert.Single(onlyShirt.Items).Name);

        var wrongCategory = await _market.ProductsAsync($"Shirt-{_tag}", "giay-dep", null, 1, 50, default);
        Assert.Empty(wrongCategory.Items);
    }

    [IntegrationFact]
    public async Task Sections_group_the_front_page_by_category()
    {
        var sections = await _market.SectionsAsync(_tag, 2, default);
        var mine = Assert.Single(sections);
        Assert.Equal(Cat, mine.Slug);
        Assert.Equal(3, mine.Total);                                 // total is the real count ...
        Assert.Equal(2, mine.Items.Count);                           // ... items are capped per section
    }

    [IntegrationFact]
    public async Task Stores_without_a_listable_product_are_not_in_the_store_list()
    {
        var stores = (await _market.StoresAsync(default)).Select(s => s.Slug).ToHashSet();
        Assert.Contains($"a{_tag}", stores);
        Assert.Contains($"b{_tag}", stores);
        Assert.DoesNotContain($"o{_tag}", stores);                   // only off-list products
        Assert.DoesNotContain($"s{_tag}", stores);                   // suspended
    }
}
