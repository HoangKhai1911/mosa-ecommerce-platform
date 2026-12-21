using System.Text.Json;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Catalog;

/// <summary>Staff-side catalog management. The tenant id always comes from the verified token.</summary>
public sealed class CatalogService
{
    private readonly ITenantDb _db;
    public CatalogService(ITenantDb db) => _db = db;

    // ---------------- categories ----------------

    public Task<List<CategoryDto>> ListCategoriesAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, ctx => ctx.Categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.ParentId, c.Name, c.Slug, c.SortOrder, c.IsActive)).ToListAsync(ct), ct);

    public async Task<CategoryDto> CreateCategoryAsync(Guid tenantId, Guid actor, CreateCategoryRequest dto, CancellationToken ct)
    {
        // The category list is fixed for the whole platform: a store can only switch on one of them.
        var platform = PlatformCategories.Find(dto.Name)
            ?? throw new AppException(400, "Choose one of the platform categories. The list is the same for every store.");
        try
        {
            return await _db.InTenantAsync(tenantId, async ctx =>
            {
                if (dto.ParentId is { } pid && !await ctx.Categories.AnyAsync(c => c.Id == pid, ct))
                    throw new AppException(400, "Parent category not found");
                if (await ctx.Categories.AnyAsync(c => c.Slug == platform.Slug, ct))
                    throw new AppException(409, "A category with this name already exists");
                var cat = new Category { TenantId = tenantId, ParentId = dto.ParentId, Name = platform.Name, Slug = platform.Slug, SortOrder = dto.SortOrder != 0 ? dto.SortOrder : platform.Order };
                ctx.Categories.Add(cat);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "category.created", new { cat.Id, cat.Name }));
                return new CategoryDto(cat.Id, cat.ParentId, cat.Name, cat.Slug, cat.SortOrder, cat.IsActive);
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "A category with this name already exists"); }
    }

    public Task<CategoryDto> UpdateCategoryAsync(Guid tenantId, Guid actor, Guid id, UpdateCategoryRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var c = await ctx.Categories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Category not found");
            if (dto.Name is not null && PlatformCategories.IsPlatformSlug(c.Slug) && !string.Equals(c.Name, dto.Name.Trim(), StringComparison.Ordinal))
                throw new AppException(400, "The name of a platform category cannot be changed.");
            if (dto.Name is not null) c.Name = dto.Name.Trim(); // slug stays stable so storefront URLs do not break
            if (dto.SortOrder is { } so) c.SortOrder = so;
            if (dto.IsActive is { } active) c.IsActive = active;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "category.updated", new { id }));
            return new CategoryDto(c.Id, c.ParentId, c.Name, c.Slug, c.SortOrder, c.IsActive);
        }, ct);

    public Task<bool> DeleteCategoryAsync(Guid tenantId, Guid actor, Guid id, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var c = await ctx.Categories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Category not found");
            if (await ctx.Products.AnyAsync(p => p.CategoryId == id, ct) || await ctx.Categories.AnyAsync(x => x.ParentId == id, ct))
                throw new AppException(409, "Category still has products or sub-categories");
            ctx.Categories.Remove(c);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "category.deleted", new { id }));
            return true;
        }, ct);

    // ---------------- products ----------------

    public Task<PageResult<ProductRow>> ListProductsAsync(Guid tenantId, string? q, ProductStatus? status, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var query = ctx.Products.AsNoTracking().Where(x => x.TenantId == tenantId);
            if (status is { } st) query = query.Where(x => x.Status == st);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = Paging.FoldedLike(q);
                var skuLike = Paging.LikeContains(q.Trim());
                query = query.Where(x => EF.Functions.Like(EF.Functions.Collate(x.Name.Replace("đ", "d").Replace("Đ", "D"), Paging.SearchCollation), like, "\\") || x.Variants.Any(v => EF.Functions.Like(v.Sku, skuLike, "\\")));
            }
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(x => x.CreatedAt).Skip((p - 1) * size).Take(size)
                .Select(x => new ProductRow(x.Id, x.Slug, x.Name, x.Status, x.Variants.Count, x.Variants.Min(v => (long?)v.PriceVnd)))
                .ToListAsync(ct);
            return new PageResult<ProductRow>(items, p, size, total);
        }, ct);
    }

    public Task<ProductDto> GetProductAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx => ToDto(await ctx.Products.AsNoTracking().Include(x => x.Variants)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Product not found")), ct);

    public async Task<ProductDto> CreateProductAsync(Guid tenantId, Guid actor, CreateProductRequest dto, CancellationToken ct)
    {
        RejectDuplicateSkus(dto.Variants.Select(v => v.Sku));
        if (dto.Status == ProductStatus.Active && dto.Variants.Count == 0) throw new AppException(400, "An active product needs a variant");
        try
        {
            return await _db.InTenantAsync(tenantId, async ctx =>
            {
                await EnforceProductQuotaAsync(ctx, tenantId, ct);
                if (dto.CategoryId is { } cid && !await ctx.Categories.AnyAsync(c => c.Id == cid, ct))
                    throw new AppException(400, "Category not found");
                var slug = await UniqueSlugAsync(ctx.Products.Select(x => x.Slug), Slugs.From(dto.Name, 90), ct);
                var product = new Product
                {
                    TenantId = tenantId, CategoryId = dto.CategoryId, Name = dto.Name.Trim(), Slug = slug,
                    Description = dto.Description, Status = dto.Status,
                    Variants = dto.Variants.Select(v => NewVariant(tenantId, v)).ToList(),
                };
                ctx.Products.Add(product);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "product.created", new { product.Id, product.Name }));
                return ToDto(product);
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "SKU or product slug already exists"); }
    }

    public Task<ProductDto> UpdateProductAsync(Guid tenantId, Guid actor, Guid id, UpdateProductRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var p = await ctx.Products.Include(x => x.Variants).FirstOrDefaultAsync(x => x.Id == id, ct)
                    ?? throw new AppException(404, "Product not found");
            if (dto.Name is not null) p.Name = dto.Name.Trim();
            if (dto.Description is not null) p.Description = dto.Description;
            if (dto.CategoryId is { } cid)
            {
                if (!await ctx.Categories.AnyAsync(c => c.Id == cid, ct)) throw new AppException(400, "Category not found");
                p.CategoryId = cid;
            }
            if (dto.Status is { } st)
            {
                if (st == ProductStatus.Active && !p.Variants.Any(v => v.IsActive))
                    throw new AppException(400, "An active product needs at least one active variant");
                p.Status = st;
            }
            p.UpdatedAt = DateTime.UtcNow;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "product.updated", new { id }));
            return ToDto(p);
        }, ct);

    public async Task<VariantDto> AddVariantAsync(Guid tenantId, Guid actor, Guid productId, VariantInput dto, CancellationToken ct)
    {
        try
        {
            return await _db.InTenantAsync(tenantId, async ctx =>
            {
                if (!await ctx.Products.AnyAsync(p => p.Id == productId, ct)) throw new AppException(404, "Product not found");
                var v = NewVariant(tenantId, dto);
                v.ProductId = productId;
                ctx.Variants.Add(v);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "variant.created", new { v.Id, v.Sku }));
                return ToDto(v);
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "SKU already exists"); }
    }

    public Task<VariantDto> UpdateVariantAsync(Guid tenantId, Guid actor, Guid productId, Guid variantId, UpdateVariantRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var v = await ctx.Variants.FirstOrDefaultAsync(x => x.Id == variantId && x.ProductId == productId, ct)
                    ?? throw new AppException(404, "Variant not found");
            // A compare-at price sent on its own must still beat the price stored today.
            if (dto.CompareAtPriceVnd is > 0 and var newCompare && newCompare <= (dto.PriceVnd ?? v.PriceVnd))
                throw new AppException(400, "The compare-at price must be higher than the price, or left empty.");
            if (dto.Name is not null) v.Name = dto.Name.Trim();
            if (dto.PriceVnd is { } price) v.PriceVnd = price; // existing orders keep their snapshot price
            if (dto.CompareAtPriceVnd is { } cmp) v.CompareAtPriceVnd = cmp;
            if (dto.WeightGrams is { } w) v.WeightGrams = w;
            if (dto.IsActive is { } active) v.IsActive = active;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "variant.updated", new { variantId }));
            return ToDto(v);
        }, ct);

    // ---------------- helpers ----------------

    private static Variant NewVariant(Guid tenantId, VariantInput v) => new()
    {
        TenantId = tenantId, Sku = v.Sku.Trim(), Name = v.Name.Trim(), PriceVnd = v.PriceVnd,
        CompareAtPriceVnd = v.CompareAtPriceVnd, WeightGrams = v.WeightGrams,
    };

    private static VariantDto ToDto(Variant v) => new(v.Id, v.Sku, v.Name, v.PriceVnd, v.CompareAtPriceVnd, v.WeightGrams, v.IsActive);

    private static ProductDto ToDto(Product p) =>
        new(p.Id, p.Slug, p.Name, p.Description, p.CategoryId, p.Status, p.Variants.Select(ToDto).ToList());

    private static void RejectDuplicateSkus(IEnumerable<string> skus)
    {
        var list = skus.Select(s => s.Trim().ToLowerInvariant()).ToList();
        if (list.Count != list.Distinct().Count()) throw new AppException(400, "Duplicate SKU in request");
    }

    /// <summary>Appends -2, -3, ... until the slug is free inside the tenant. The unique index still guards races.</summary>
    private static async Task<string> UniqueSlugAsync(IQueryable<string> existing, string baseSlug, CancellationToken ct)
    {
        if (baseSlug.Length == 0) baseSlug = "item";
        var taken = (await existing.Where(s => s.StartsWith(baseSlug)).ToListAsync(ct)).ToHashSet();
        if (!taken.Contains(baseSlug)) return baseSlug;
        for (var i = 2; ; i++) if (!taken.Contains($"{baseSlug}-{i}")) return $"{baseSlug}-{i}";
    }

    /// <summary>The plan quota "products" caps non-archived products. No plan or no quota key means unlimited.</summary>
    private static async Task EnforceProductQuotaAsync(EcomDbContext ctx, Guid tenantId, CancellationToken ct)
    {
        var quotas = await (from t in ctx.Tenants
                            join pl in ctx.Plans on t.PlanId equals pl.Id
                            where t.Id == tenantId
                            select pl.Quotas).FirstOrDefaultAsync(ct);
        if (quotas is null) return;
        using var doc = JsonDocument.Parse(quotas);
        if (!doc.RootElement.TryGetProperty("products", out var limitEl) || !limitEl.TryGetInt32(out var limit)) return;
        var count = await ctx.Products.CountAsync(p => p.Status != ProductStatus.Archived, ct);
        if (count >= limit) throw new AppException(402, $"Your plan allows {limit} products. Archive some or upgrade the plan.");
    }
}
