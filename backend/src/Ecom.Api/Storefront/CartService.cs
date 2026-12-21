using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Storefront;

public sealed class CartService
{
    public const int MaxLines = 50;
    public const int MaxPerLine = 99;
    private readonly ITenantDb _db;
    public CartService(ITenantDb db) => _db = db;

    public Task<CartView> GetAsync(Guid tenantId, Guid userId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            return ToView(await LoadLinesAsync(ctx, account, ct));
        }, ct);

    public async Task<CartView> SetItemAsync(Guid tenantId, Guid userId, SetCartItemRequest dto, CancellationToken ct)
    {
        try
        {
            return await _db.InTenantAsync(tenantId, async ctx =>
            {
                var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
                if (dto.Quantity == 0 && !dto.Add)
                {
                    await ctx.CartItems.Where(c => c.CustomerAccountId == account && c.VariantId == dto.VariantId).ExecuteDeleteAsync(ct);
                }
                else if (dto.Quantity > 0)
                {
                    var sellable = await ctx.Variants.AnyAsync(v => v.Id == dto.VariantId && v.IsActive && v.Product!.Status == ProductStatus.Active, ct);
                    if (!sellable) throw new AppException(404, "Product not available");

                    var existing = await ctx.CartItems.Where(c => c.CustomerAccountId == account && c.VariantId == dto.VariantId)
                        .Select(c => (int?)c.Quantity).FirstOrDefaultAsync(ct);
                    var target = dto.Add ? (existing ?? 0) + dto.Quantity : dto.Quantity;
                    if (target > MaxPerLine)
                        throw new AppException(400, $"You can buy at most {MaxPerLine} of one item at a time.");

                    // Stock is checked here so a sold-out item never reaches the cart; checkout still re-checks under a lock.
                    // Lowering a line is always allowed, even when the shelf has since emptied.
                    if (target > (existing ?? 0))
                    {
                        var available = await ctx.InventoryLevels.Where(l => l.VariantId == dto.VariantId)
                            .SumAsync(l => (int?)(l.OnHand - l.Reserved), ct) ?? 0;
                        if (available <= 0) throw new AppException(409, "This item is sold out.");
                        if (target > available)
                            throw new AppException(409, existing is > 0
                                ? $"Only {available} left, and you already have {existing} in your cart."
                                : $"Only {available} left.");
                    }

                    var now = DateTime.UtcNow;
                    var updated = await ctx.CartItems.Where(c => c.CustomerAccountId == account && c.VariantId == dto.VariantId)
                        .ExecuteUpdateAsync(s => s.SetProperty(c => c.Quantity, target).SetProperty(c => c.UpdatedAt, now), ct);
                    if (updated == 0)
                    {
                        if (await ctx.CartItems.CountAsync(c => c.CustomerAccountId == account, ct) >= MaxLines)
                            throw new AppException(400, $"A cart holds at most {MaxLines} different items");
                        ctx.CartItems.Add(new CartItem { TenantId = tenantId, CustomerAccountId = account, VariantId = dto.VariantId, Quantity = target });
                        await ctx.SaveChangesAsync(ct);
                    }
                }
                return ToView(await LoadLinesAsync(ctx, account, ct));
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "Cart was modified concurrently, please retry"); }
    }

    public Task ClearAsync(Guid tenantId, Guid userId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            await ctx.CartItems.Where(c => c.CustomerAccountId == account).ExecuteDeleteAsync(ct);
            return true;
        }, ct);

    /// <summary>
    /// After an order made from the cart was placed (through the assistant): takes the ordered quantities off the matching cart lines.
    /// A line is deleted when all of it was ordered; lines the order did not contain are left alone.
    /// </summary>
    public Task RemoveOrderedAsync(Guid tenantId, Guid userId, IReadOnlyList<(Guid VariantId, int Quantity)> ordered, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var ids = ordered.Select(o => o.VariantId).Distinct().ToList();
            var lines = await ctx.CartItems.Where(c => c.CustomerAccountId == account && ids.Contains(c.VariantId)).ToListAsync(ct);
            var now = DateTime.UtcNow;
            foreach (var line in lines)
            {
                var quantity = ordered.Where(o => o.VariantId == line.VariantId).Sum(o => o.Quantity);
                if (quantity >= line.Quantity) ctx.CartItems.Remove(line);
                else { line.Quantity -= quantity; line.UpdatedAt = now; }
            }
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);

    /// <summary>Prices always come from the catalog, never from the client or a stale cart.</summary>
    public static async Task<List<CartLine>> LoadLinesAsync(EcomDbContext ctx, Guid accountId, CancellationToken ct) =>
        await (from c in ctx.CartItems.AsNoTracking()
               where c.CustomerAccountId == accountId
               join v in ctx.Variants on c.VariantId equals v.Id
               orderby v.Id
               select new CartLine(v.Id, v.Sku, v.Product!.Name, v.Name, v.PriceVnd, c.Quantity, v.PriceVnd * c.Quantity,
                   ctx.InventoryLevels.Where(l => l.VariantId == v.Id).Sum(l => (int?)(l.OnHand - l.Reserved)) ?? 0,
                   v.IsActive && v.Product!.Status == ProductStatus.Active)).ToListAsync(ct);

    /// <summary>
    /// The same lines as the cart would give, but for an explicit list (the assistant's draft order), without touching the cart.
    /// Prices and stock come from the catalog; a variant that does not exist in this store is a 404. Ordered by variant id like the cart.
    /// </summary>
    public static async Task<List<CartLine>> LinesForAsync(EcomDbContext ctx, IReadOnlyList<(Guid VariantId, int Quantity)> wanted, CancellationToken ct)
    {
        var quantities = wanted.GroupBy(w => w.VariantId).ToDictionary(g => g.Key, g => g.Sum(w => w.Quantity));
        var ids = quantities.Keys.ToList();
        var rows = await (from v in ctx.Variants.AsNoTracking()
                          where ids.Contains(v.Id)
                          orderby v.Id
                          select new
                          {
                              v.Id, v.Sku, ProductName = v.Product!.Name, v.Name, v.PriceVnd,
                              Available = ctx.InventoryLevels.Where(l => l.VariantId == v.Id).Sum(l => (int?)(l.OnHand - l.Reserved)) ?? 0,
                              Purchasable = v.IsActive && v.Product!.Status == ProductStatus.Active,
                          }).ToListAsync(ct);
        if (rows.Count != ids.Count) throw new AppException(404, "Product not available");
        return rows.Select(r => new CartLine(r.Id, r.Sku, r.ProductName, r.Name, r.PriceVnd, quantities[r.Id], r.PriceVnd * quantities[r.Id], r.Available, r.Purchasable)).ToList();
    }

    public static CartView ToView(List<CartLine> lines) => new(lines, lines.Sum(l => l.LineTotalVnd));
}
