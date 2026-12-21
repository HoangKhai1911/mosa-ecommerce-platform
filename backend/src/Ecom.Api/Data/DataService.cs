using System.ComponentModel.DataAnnotations;
using System.Text;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Data;

public sealed class ImportProductsRequest
{
    [Required, MaxLength(2_000_000)] public string Csv { get; init; } = "";
    /// <summary>Validate only: report what would happen without changing anything.</summary>
    public bool DryRun { get; init; }
}

public sealed class ImportJsonRequest
{
    [Required, MaxLength(2_000_000)] public string Json { get; init; } = "";
    public bool DryRun { get; init; }
}

public sealed record ImportError(int Row, string Message);
/// <summary>Errors stop the import. Warnings do not: they list products that were saved but will not appear on the marketplace (no valid platform category).</summary>
public sealed record ImportResult(bool Applied, int ProductsCreated, int VariantsCreated, int VariantsUpdated, IReadOnlyList<ImportError> Errors,
    IReadOnlyList<ImportError>? Warnings = null);

/// <summary>CSV export of store data and CSV import of products. Everything runs inside the tenant scope (row-level security).</summary>
public sealed class DataService
{
    public const int MaxImportRows = 2000;
    private static readonly string[] ProductHeader = { "product_name", "description", "status", "sku", "variant_name", "price_vnd", "compare_at_price_vnd", "weight_grams" };
    /// <summary>Columns an import accepts: the export columns plus the optional platform category (last).</summary>
    private static readonly string[] ImportHeader = ProductHeader.Append("category").ToArray();

    private const int VietnamOffsetHours = 7;
    private readonly ITenantDb _db;
    private readonly Ecom.Api.Inventory.InventoryService _inventory;
    public DataService(ITenantDb db, Ecom.Api.Inventory.InventoryService inventory) { _db = db; _inventory = inventory; }

    // ---------------- export ----------------

    public Task<string> ExportAsync(Guid tenantId, Guid actor, string kind, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            string csv;
            switch (kind)
            {
                case "products":
                {
                    var rows = await ctx.Variants.AsNoTracking().OrderBy(v => v.Product!.Name).ThenBy(v => v.Sku)
                        .Select(v => new { v.Product!.Name, v.Product.Description, Status = v.Product.Status, v.Sku, VName = v.Name, v.PriceVnd, v.CompareAtPriceVnd, v.WeightGrams }).ToListAsync(ct);
                    csv = Csv.Write(ProductHeader, rows.Select(r => new object?[] { r.Name, r.Description, r.Status.ToString(), r.Sku, r.VName, r.PriceVnd, r.CompareAtPriceVnd, r.WeightGrams }));
                    break;
                }
                case "inventory":
                {
                    var rows = await (from l in ctx.InventoryLevels.AsNoTracking()
                                      join v in ctx.Variants on l.VariantId equals v.Id
                                      join w in ctx.Warehouses on l.WarehouseId equals w.Id
                                      orderby w.Name, v.Sku
                                      select new { w.Name, v.Sku, Product = v.Product!.Name, l.OnHand, l.Reserved }).ToListAsync(ct);
                    csv = Csv.Write(new[] { "warehouse", "sku", "product_name", "on_hand", "reserved", "available" },
                        rows.Select(r => new object?[] { r.Name, r.Sku, r.Product, r.OnHand, r.Reserved, r.OnHand - r.Reserved }));
                    break;
                }
                case "customers":
                {
                    var rows = await (from a in ctx.CustomerAccounts.AsNoTracking()
                                      join u in ctx.Users on a.UserId equals u.Id
                                      orderby a.CreatedAt
                                      select new { u.Email, a.FullName, a.Phone, a.LifetimeSpendVnd, a.PointsBalance, a.IsActive, a.CreatedAt }).ToListAsync(ct);
                    csv = Csv.Write(new[] { "email", "full_name", "phone", "lifetime_spend_vnd", "points_balance", "active", "created_at" },
                        rows.Select(r => new object?[] { r.Email, r.FullName, r.Phone, r.LifetimeSpendVnd, r.PointsBalance, r.IsActive, r.CreatedAt.AddHours(VietnamOffsetHours) }));
                    break;
                }
                case "orders":
                {
                    var rows = await ctx.Orders.AsNoTracking().OrderByDescending(o => o.CreatedAt).Take(50_000)
                        .Select(o => new { o.Number, o.CreatedAt, o.Status, o.PaymentMethod, o.SubtotalVnd, o.DiscountVnd, o.TierDiscountVnd, o.PointsDiscountVnd, o.ShippingFeeVnd, o.TotalVnd, o.CouponCode, o.ShipName, o.ShipPhone, o.ShipAddress }).ToListAsync(ct);
                    csv = Csv.Write(new[] { "order_number", "created_at", "status", "payment_method", "subtotal_vnd", "coupon_discount_vnd", "vip_discount_vnd", "points_discount_vnd", "shipping_vnd", "total_vnd", "coupon", "ship_name", "ship_phone", "ship_address" },
                        rows.Select(o => new object?[] { o.Number, o.CreatedAt.AddHours(VietnamOffsetHours), o.Status.ToString(), o.PaymentMethod.ToString(), o.SubtotalVnd, o.DiscountVnd, o.TierDiscountVnd, o.PointsDiscountVnd, o.ShippingFeeVnd, o.TotalVnd, o.CouponCode, o.ShipName, o.ShipPhone, o.ShipAddress }));
                    break;
                }
                default: throw new AppException(404, "Unknown export. Use products, inventory, customers or orders");
            }
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "data.exported", new { kind }));
            return csv;
        }, ct);

    // ---------------- import ----------------

    private sealed record Line(int Row, string Product, string? Description, ProductStatus Status, bool HasStatus, string Sku, string VariantName, long Price, long? Compare, int Weight, string Category);

    public Task<ImportResult> ImportProductsAsync(Guid tenantId, Guid actor, ImportProductsRequest dto, CancellationToken ct)
    {
        List<List<string>> table;
        try { table = Csv.Parse(dto.Csv); }
        catch (FormatException e) { return Task.FromResult(Fail(1, e.Message)); }
        return ImportTableAsync(tenantId, actor, table, dto.DryRun, ProductStatus.Draft, ct);
    }

    /// <summary>
    /// Imports a JSON catalog (see CatalogJson). Products default to Active so they are on sale at once;
    /// optional per-variant "stock" is put into the default warehouse.
    /// </summary>
    public async Task<ImportResult> ImportJsonAsync(Guid tenantId, Guid actor, string json, bool dryRun, CancellationToken ct)
    {
        var parsed = CatalogJson.Parse(json, ImportHeader);
        if (parsed.Error is { } err) return Fail(err.Row, err.Message);
        var result = await ImportTableAsync(tenantId, actor, parsed.Table!, dryRun, ProductStatus.Active, ct);
        if (!result.Applied || parsed.Stock.Count == 0) return result;

        var warehouseId = await _inventory.EnsureDefaultWarehouseAsync(tenantId, ct);
        await _db.InTenantAsync(tenantId, async ctx =>
        {
            var skus = parsed.Stock.Keys.Select(k => k.ToLower()).ToList();
            var variants = await ctx.Variants.Where(v => skus.Contains(v.Sku.ToLower())).Select(v => new { v.Id, v.Sku }).ToListAsync(ct);
            var existing = await ctx.InventoryLevels.Where(l => l.WarehouseId == warehouseId).Select(l => l.VariantId).ToListAsync(ct);
            foreach (var v in variants)
            {
                if (existing.Contains(v.Id)) continue; // never overwrite stock that is already being managed
                var qty = parsed.Stock.First(s => string.Equals(s.Key, v.Sku, StringComparison.OrdinalIgnoreCase)).Value;
                if (qty <= 0) continue;
                ctx.InventoryLevels.Add(new InventoryLevel { TenantId = tenantId, VariantId = v.Id, WarehouseId = warehouseId, OnHand = qty });
                ctx.StockMovements.Add(new StockMovement { TenantId = tenantId, VariantId = v.Id, WarehouseId = warehouseId, Kind = StockMovementKind.Adjust, Quantity = qty, ActorUserId = actor, Note = "Initial stock from catalog import" });
            }
            return 1;
        }, ct);
        return result;
    }

    private async Task<ImportResult> ImportTableAsync(Guid tenantId, Guid actor, List<List<string>> table, bool dryRun, ProductStatus defaultStatus, CancellationToken ct)
    {
        if (table.Count == 0) return Fail(1, "The file is empty");

        var header = table[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        foreach (var required in new[] { "product_name", "sku", "variant_name", "price_vnd" })
            if (!header.Contains(required)) return Fail(1, $"Missing column \"{required}\". Expected columns: {string.Join(", ", ImportHeader)}");
        var unknown = header.Where(h => !ImportHeader.Contains(h)).ToList();
        if (unknown.Count > 0) return Fail(1, $"Unknown column(s): {string.Join(", ", unknown)}");
        if (header.Count != header.Distinct().Count()) return Fail(1, "A column appears twice");
        if (table.Count - 1 > MaxImportRows) return Fail(1, $"At most {MaxImportRows} rows per import");

        var errors = new List<ImportError>();
        var lines = new List<Line>();
        string Get(List<string> r, string col) { var i = header.IndexOf(col); return i >= 0 && i < r.Count ? r[i].Trim() : ""; }

        for (var i = 1; i < table.Count; i++)
        {
            var r = table[i];
            var row = i + 1; // 1-based line number as the user sees it in a spreadsheet
            var name = Get(r, "product_name");
            var sku = Get(r, "sku");
            var vname = Get(r, "variant_name");
            if (name.Length is 0 or > 200) { errors.Add(new(row, "product_name is required (max 200 characters)")); continue; }
            if (!System.Text.RegularExpressions.Regex.IsMatch(sku, @"^[A-Za-z0-9._-]{1,64}$")) { errors.Add(new(row, "sku: 1-64 letters, digits, . _ -")); continue; }
            if (vname.Length is 0 or > 200) { errors.Add(new(row, "variant_name is required (max 200 characters)")); continue; }
            if (!long.TryParse(Get(r, "price_vnd"), out var price) || price < 0 || price > 100_000_000_000) { errors.Add(new(row, "price_vnd must be a whole number of dong, 0 or more")); continue; }
            long? compare = null;
            var cs = Get(r, "compare_at_price_vnd");
            if (cs.Length > 0)
            {
                if (!long.TryParse(cs, out var cv) || cv < 0 || cv > 100_000_000_000) { errors.Add(new(row, "compare_at_price_vnd must be a whole number of dong")); continue; }
                compare = cv;
            }
            var weight = 0;
            var ws = Get(r, "weight_grams");
            if (ws.Length > 0 && (!int.TryParse(ws, out weight) || weight < 0 || weight > 1_000_000)) { errors.Add(new(row, "weight_grams must be a whole number between 0 and 1000000")); continue; }
            var status = defaultStatus;
            var ss = Get(r, "status");
            var hasStatus = ss.Length > 0;
            if (hasStatus && !Enum.TryParse(ss, true, out status)) { errors.Add(new(row, "status must be Draft, Active or Archived")); continue; }
            var desc = Get(r, "description");
            if (desc.Length > 8000) { errors.Add(new(row, "description is too long (max 8000 characters)")); continue; }
            var category = Get(r, "category");
            if (category.Length > 120) { errors.Add(new(row, "category is too long (max 120 characters)")); continue; }
            lines.Add(new Line(row, name, desc.Length == 0 ? null : desc, status, hasStatus, sku, vname, price, compare, weight, category));
        }
        foreach (var dup in lines.GroupBy(l => l.Sku, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add(new(dup.Skip(1).First().Row, $"SKU {dup.Key} appears more than once in the file"));
        if (errors.Count > 0) return new ImportResult(false, 0, 0, 0, errors.OrderBy(e => e.Row).Take(100).ToList());

        return await _db.InTenantAsync(tenantId, async ctx =>
        {
            var skus = lines.Select(l => l.Sku.ToLower()).ToList();
            var existing = await ctx.Variants.Include(v => v.Product).Where(v => skus.Contains(v.Sku.ToLower())).ToListAsync(ct);
            var bySku = existing.ToDictionary(v => v.Sku, StringComparer.OrdinalIgnoreCase);
            var allProducts = await ctx.Products.Select(p => new { p.Id, p.Name, p.Slug }).ToListAsync(ct);
            var productByName = allProducts.GroupBy(p => p.Name.ToLower()).ToDictionary(g => g.Key, g => g.First().Id);
            var takenSlugs = allProducts.Select(p => p.Slug).ToHashSet();

            var created = new Dictionary<string, Product>();
            int productsCreated = 0, variantsCreated = 0, variantsUpdated = 0;
            var quotaChecked = false;

            // The platform's categories are fixed. The store's own copy of one is created the first time a product needs it.
            var storeCategories = (await ctx.Categories.ToListAsync(ct)).GroupBy(c => c.Slug).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var warnings = new List<ImportError>();
            var warnedProducts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Guid? CategoryFor(Line line)
            {
                var platform = PlatformCategories.Find(line.Category);
                if (platform is null)
                {
                    if (warnedProducts.Add(line.Product))
                        warnings.Add(new(line.Row, line.Category.Length == 0
                            ? $"\"{line.Product}\" has no category, so it will not be listed on the marketplace. Use one of the platform categories."
                            : $"\"{line.Product}\": \"{line.Category}\" is not a platform category, so it will not be listed on the marketplace."));
                    return null;
                }
                if (!storeCategories.TryGetValue(platform.Slug, out var cat))
                {
                    cat = new Category { TenantId = tenantId, Name = platform.Name, Slug = platform.Slug, SortOrder = platform.Order };
                    storeCategories[platform.Slug] = cat;
                    ctx.Categories.Add(cat);
                }
                return cat.Id;
            }

            foreach (var l in lines)
            {
                if (bySku.TryGetValue(l.Sku, out var v))
                {
                    if (!string.Equals(v.Product!.Name, l.Product, StringComparison.OrdinalIgnoreCase))
                        errors.Add(new(l.Row, $"SKU {l.Sku} already belongs to product \"{v.Product.Name}\""));
                    else
                    {
                        v.Name = l.VariantName; v.PriceVnd = l.Price; v.CompareAtPriceVnd = l.Compare; v.WeightGrams = l.Weight;
                        if (l.Description is not null) v.Product.Description = l.Description;
                        if (l.HasStatus) v.Product.Status = l.Status;
                        if (l.Category.Length > 0 && CategoryFor(l) is { } updatedCategory) v.Product.CategoryId = updatedCategory;
                        v.Product.UpdatedAt = DateTime.UtcNow;
                        variantsUpdated++;
                    }
                    continue;
                }
                var key = l.Product.ToLowerInvariant();
                var variant = new Variant { TenantId = tenantId, Sku = l.Sku, Name = l.VariantName, PriceVnd = l.Price, CompareAtPriceVnd = l.Compare, WeightGrams = l.Weight };
                if (created.TryGetValue(key, out var np)) { np.Variants.Add(variant); }
                else if (productByName.TryGetValue(key, out var pid)) { variant.ProductId = pid; ctx.Variants.Add(variant); }
                else
                {
                    if (!quotaChecked) { quotaChecked = true; await EnforceQuotaAsync(ctx, tenantId, lines, productByName, bySku, ct); }
                    var slug = UniqueSlug(Slugs.From(l.Product, 90), takenSlugs);
                    var product = new Product { TenantId = tenantId, CategoryId = CategoryFor(l), Name = l.Product, Slug = slug, Description = l.Description, Status = l.Status };
                    product.Variants.Add(variant);
                    ctx.Products.Add(product);
                    created[key] = product;
                    productsCreated++;
                }
                variantsCreated++;
            }
            if (errors.Count > 0 || dryRun)
            {
                ctx.ChangeTracker.Clear(); // nothing is saved
                return new ImportResult(false, productsCreated, variantsCreated, variantsUpdated, errors.OrderBy(e => e.Row).Take(100).ToList(), warnings.Take(100).ToList());
            }
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "data.imported", new { kind = "products", productsCreated, variantsCreated, variantsUpdated, notListed = warnings.Count }));
            return new ImportResult(true, productsCreated, variantsCreated, variantsUpdated, errors, warnings.Take(100).ToList());
        }, ct);
    }

    private static ImportResult Fail(int row, string message) => new(false, 0, 0, 0, new[] { new ImportError(row, message) });

    private static string UniqueSlug(string baseSlug, HashSet<string> taken)
    {
        if (baseSlug.Length == 0) baseSlug = "item";
        var slug = baseSlug;
        for (var i = 2; !taken.Add(slug); i++) slug = $"{baseSlug}-{i}";
        return slug;
    }

    /// <summary>Plan quota "products": count the products this import would add before saving anything.</summary>
    private static async Task EnforceQuotaAsync(EcomDbContext ctx, Guid tenantId, List<Line> lines,
        Dictionary<string, Guid> productByName, Dictionary<string, Variant> bySku, CancellationToken ct)
    {
        var quotas = await (from t in ctx.Tenants join pl in ctx.Plans on t.PlanId equals pl.Id where t.Id == tenantId select pl.Quotas).FirstOrDefaultAsync(ct);
        if (quotas is null) return;
        using var doc = System.Text.Json.JsonDocument.Parse(quotas);
        if (!doc.RootElement.TryGetProperty("products", out var el) || !el.TryGetInt32(out var limit)) return;
        var newProducts = lines.Where(l => !bySku.ContainsKey(l.Sku) && !productByName.ContainsKey(l.Product.ToLowerInvariant()))
            .Select(l => l.Product.ToLowerInvariant()).Distinct().Count();
        var count = await ctx.Products.CountAsync(p => p.Status != ProductStatus.Archived, ct);
        if (count + newProducts > limit)
            throw new AppException(402, $"Your plan allows {limit} products; this import would bring you to {count + newProducts}.");
    }
}

[ApiController]
[Route("api/data")]
public sealed class DataController : ControllerBase
{
    private readonly DataService _svc;
    public DataController(DataService svc) => _svc = svc;

    [HttpGet("export/{kind}"), RequirePermissions("data.export")]
    public async Task<IActionResult> Export(string kind, CancellationToken ct)
    {
        var csv = await _svc.ExportAsync(User.RequireTenantId(), User.UserId(), kind, ct);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(); // BOM so Excel reads Vietnamese correctly
        return File(bytes, "text/csv; charset=utf-8", $"{kind}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpPost("import/products"), RequirePermissions("data.import")]
    public async Task<IActionResult> ImportProducts(ImportProductsRequest dto, CancellationToken ct) =>
        Ok(await _svc.ImportProductsAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPost("import/catalog-json"), RequirePermissions("data.import")]
    public async Task<IActionResult> ImportCatalogJson(ImportJsonRequest dto, CancellationToken ct) =>
        Ok(await _svc.ImportJsonAsync(User.RequireTenantId(), User.UserId(), dto.Json, dto.DryRun, ct));
}
