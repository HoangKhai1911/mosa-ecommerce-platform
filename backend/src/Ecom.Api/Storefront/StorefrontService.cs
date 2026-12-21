using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Storefront;

/// <summary>Public, read-only catalog of an Active store. Only Active products and variants are ever exposed.</summary>
public sealed class StorefrontService
{
    private readonly ITenantDb _db;
    private readonly StoreResolver _stores;

    public StorefrontService(ITenantDb db, StoreResolver stores)
    {
        _db = db;
        _stores = stores;
    }

    public async Task<List<CategoryDto2>> CategoriesAsync(string storeSlug, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        return await _db.InTenantAsync(tid, ctx => ctx.Categories.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new CategoryDto2(c.Slug, c.Name, c.ParentId == null ? null : ctx.Categories.Where(p => p.Id == c.ParentId).Select(p => p.Slug).FirstOrDefault()))
            .ToListAsync(ct), ct);
    }

    public async Task<PageResult<ProductCard>> ProductsAsync(string storeSlug, string? q, string? categorySlug, int? page, int? pageSize, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        var (p, size) = Paging.Normalize(page, pageSize);
        return await _db.InTenantAsync(tid, async ctx =>
        {
            var query = ctx.Products.AsNoTracking()
                .Where(x => x.TenantId == tid && x.Status == ProductStatus.Active && x.Variants.Any(v => v.IsActive));
            if (!string.IsNullOrWhiteSpace(categorySlug))
                query = query.Where(x => ctx.Categories.Any(c => c.Id == x.CategoryId && c.Slug == categorySlug && c.IsActive));
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Paging.FoldedLike(q);
                query = query.Where(x => EF.Functions.Like(EF.Functions.Collate(x.Name.Replace("đ", "d").Replace("Đ", "D"), Paging.SearchCollation), like, "\\"));
            }
            var total = await query.CountAsync(ct);
            var items = await CardsOfAsync(ctx, query.OrderByDescending(x => x.CreatedAt).Skip((p - 1) * size).Take(size), ct);
            return new PageResult<ProductCard>(items, p, size, total);
        }, ct);
    }

    /// <summary>Cards (price, stock, first picture, star rating) for an already filtered and paged set of products.</summary>
    private static async Task<List<ProductCard>> CardsOfAsync(EcomDbContext ctx, IQueryable<Product> query, CancellationToken ct)
    {
        var items = await query
            .Select(x => new ProductCard(x.Id, x.Slug, x.Name,
                x.Variants.Where(v => v.IsActive).Min(v => (long?)v.PriceVnd),
                x.Variants.Any(v => v.IsActive && ctx.InventoryLevels.Any(l => l.VariantId == v.Id && l.OnHand > l.Reserved)),
                ctx.ProductImages.Where(i => i.ProductId == x.Id).OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).Select(i => (Guid?)i.Id).FirstOrDefault()))
            .ToListAsync(ct);
        var ratings = await Reviews.ReviewsService.RatingsAsync(ctx, items.Select(i => i.Id).ToList(), ct);
        return items.Select(i => ratings.TryGetValue(i.Id, out var r) ? i with { Rating = r.Average, ReviewCount = r.Count } : i).ToList();
    }

    /// <summary>The Active products of this store with the given slugs, in the order asked. Unknown or unpublished slugs are skipped.</summary>
    public async Task<List<ProductCard>> CardsAsync(string storeSlug, IReadOnlyList<string> slugs, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        if (slugs.Count == 0) return new List<ProductCard>();
        return await _db.InTenantAsync(tid, async ctx =>
        {
            var query = ctx.Products.AsNoTracking()
                .Where(x => x.TenantId == tid && x.Status == ProductStatus.Active && x.Variants.Any(v => v.IsActive) && slugs.Contains(x.Slug));
            var cards = await CardsOfAsync(ctx, query, ct);
            var order = slugs.Distinct().Select((s, i) => (s, i)).ToDictionary(t => t.s, t => t.i);
            return cards.OrderBy(c => order.GetValueOrDefault(c.Slug, int.MaxValue)).ToList();
        }, ct);
    }

    public async Task<ProductDetail> ProductAsync(string storeSlug, string productSlug, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        return await _db.InTenantAsync(tid, async ctx =>
        {
            var p = await ctx.Products.AsNoTracking()
                .Where(x => x.TenantId == tid && x.Slug == productSlug && x.Status == ProductStatus.Active)
                .Select(x => new
                {
                    x.Id, x.Slug, x.Name, x.Description,
                    CategorySlug = ctx.Categories.Where(c => c.Id == x.CategoryId).Select(c => c.Slug).FirstOrDefault(),
                    Variants = x.Variants.Where(v => v.IsActive).OrderBy(v => v.PriceVnd).Select(v => new
                    {
                        v.Id, v.Sku, v.Name, v.PriceVnd, v.CompareAtPriceVnd,
                        Available = ctx.InventoryLevels.Where(l => l.VariantId == v.Id).Sum(l => (int?)(l.OnHand - l.Reserved)) ?? 0,
                    }).ToList(),
                }).FirstOrDefaultAsync(ct) ?? throw new AppException(404, "Product not found");
            var images = await ctx.ProductImages.AsNoTracking().Where(i => i.ProductId == p.Id)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).Select(i => i.Id).ToListAsync(ct);
            return new ProductDetail(p.Id, p.Slug, p.Name, p.Description, p.CategorySlug,
                p.Variants.Select(v => new VariantView(v.Id, v.Sku, v.Name, v.PriceVnd, v.CompareAtPriceVnd, v.Available)).ToList(), images);
        }, ct);
    }
}

public sealed record CategoryDto2(string Slug, string Name, string? ParentSlug);
