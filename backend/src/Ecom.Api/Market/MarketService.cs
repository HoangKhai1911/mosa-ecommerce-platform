using System.ComponentModel.DataAnnotations;
using Ecom.Api.Auth;
using Ecom.Api.Common;
using Ecom.Api.Reviews;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Market;

/// <summary>
/// A product on the marketplace. Besides the product it names who sells it: the store's display name, its brand and its registered
/// business name, how many orders the store has delivered, and the product's star rating. Snippet is the start of the description.
/// </summary>
public sealed record MarketCard(Guid Id, string Slug, string Name, long? MinPriceVnd, bool InStock, string StoreSlug, string StoreName, Guid? ImageId = null,
    string? CategorySlug = null, string? CategoryName = null, string? Snippet = null, string? Brand = null, string? LegalName = null,
    int StoreOrdersSold = 0, double Rating = 0, int ReviewCount = 0);
public sealed record MarketStore(string Slug, string Name, int OrdersSold = 0);
/// <summary>One of the platform's fixed categories that currently has visible products. Stores' categories with the same slug are one entry.</summary>
public sealed record MarketCategory(string Slug, string? Name, int ProductCount);
public sealed record MarketSection(string Slug, string? Name, int Total, IReadOnlyList<MarketCard> Items);

public sealed class ShopperRegisterRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
    [Required, MinLength(12), MaxLength(128)] public string Password { get; init; } = "";
    [Required, MinLength(2), MaxLength(120)] public string FullName { get; init; } = "";
    [RegularExpression(@"^(\+84|0)\d{9,10}$", ErrorMessage = "Invalid phone number")] public string? Phone { get; init; }
}

public sealed class UpdateShopperRequest
{
    [MinLength(2), MaxLength(120)] public string? FullName { get; init; }
    [RegularExpression(@"^(\+84|0)\d{9,10}$", ErrorMessage = "Invalid phone number")] public string? Phone { get; init; }
}

public sealed record LastShipping(string Name, string Phone, string Address);
public sealed record ShopperProfile(string Email, string FullName, string? Phone, bool EmailVerified, LastShipping? LastShipping);

public sealed record ShopperSession(string AccessToken, string RefreshToken, string FullName);

/// <summary>
/// One shopper account for the whole marketplace. The shopper signs in once; opening a store mints a token for that store
/// and creates the store's customer account (points, VIP tier, orders) the first time.
/// </summary>
public sealed class ShopperService
{
    private readonly ITenantDb _db;
    private readonly IPasswordService _passwords;
    private readonly SessionsService _sessions;
    private readonly StoreResolver _stores;

    public ShopperService(ITenantDb db, IPasswordService passwords, SessionsService sessions, StoreResolver stores)
    { _db = db; _passwords = passwords; _sessions = sessions; _stores = stores; }

    public async Task<ShopperSession> RegisterAsync(ShopperRegisterRequest dto, CancellationToken ct)
    {
        var email = dto.Email.Trim().ToLowerInvariant();
        var hash = _passwords.Hash(dto.Password);
        try
        {
            var userId = await _db.InSystemAsync(async ctx =>
            {
                if (await ctx.Users.AnyAsync(u => u.Email == email, ct)) throw new AppException(409, "These registration details are already in use");
                var user = new User { Email = email, Phone = dto.Phone, FullName = dto.FullName.Trim(), PasswordHash = hash, UserType = UserType.Customer };
                ctx.Users.Add(user);
                ctx.AuditLogs.Add(AuditLog.Create(null, user.Id, "shopper.registered"));
                return user.Id;
            }, ct);
            var pair = await _sessions.StartAsync(userId, UserType.Customer, null, ct);
            return new ShopperSession(pair.AccessToken, pair.RefreshToken, dto.FullName.Trim());
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            throw new AppException(409, "These registration details are already in use");
        }
    }

    public async Task<ShopperSession> LoginAsync(string email, string password, CancellationToken ct)
    {
        email = email.Trim().ToLowerInvariant();
        var user = await _db.UnscopedAsync(ctx => ctx.Users.FirstOrDefaultAsync(u => u.Email == email, ct), ct);
        if (!_passwords.Verify(user?.PasswordHash, password) || user is null || user.UserType != UserType.Customer)
            throw new AppException(401, "Invalid email or password");
        var pair = await _sessions.StartAsync(user.Id, UserType.Customer, null, ct);
        return new ShopperSession(pair.AccessToken, pair.RefreshToken, user.FullName ?? email);
    }

    public Task<ShopperProfile> ProfileAsync(Guid userId, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var u = await ctx.Users.AsNoTracking().Where(x => x.Id == userId && x.UserType == UserType.Customer).FirstOrDefaultAsync(ct)
                    ?? throw new AppException(403, "Not a shopper account");
            var last = await ctx.Orders.AsNoTracking()
                .Where(o => ctx.CustomerAccounts.Any(a => a.Id == o.CustomerAccountId && a.UserId == userId))
                .OrderByDescending(o => o.CreatedAt).Select(o => new LastShipping(o.ShipName, o.ShipPhone, o.ShipAddress)).FirstOrDefaultAsync(ct);
            return new ShopperProfile(u.Email, u.FullName ?? u.Email.Split('@')[0], u.Phone, u.EmailVerifiedAt != null, last);
        }, ct);

    public async Task<ShopperProfile> UpdateAsync(Guid userId, UpdateShopperRequest dto, CancellationToken ct)
    {
        await _db.InSystemAsync(async ctx =>
        {
            var u = await ctx.Users.FirstOrDefaultAsync(x => x.Id == userId && x.UserType == UserType.Customer, ct) ?? throw new AppException(403, "Not a shopper account");
            if (dto.FullName is not null) u.FullName = dto.FullName.Trim();
            if (dto.Phone is not null) u.Phone = dto.Phone.Length == 0 ? null : dto.Phone;
            return 1;
        }, ct);
        return await ProfileAsync(userId, ct);
    }

    /// <summary>Gives a signed-in shopper access to one store, creating their account there on first use.</summary>
    public async Task<CustomerAuthResult> JoinAsync(Guid userId, string storeSlug, CancellationToken ct)
    {
        var tenantId = await _stores.ResolveAsync(storeSlug, ct);
        var (accountId, name) = await _db.InSystemAsync(async ctx =>
        {
            var user = await ctx.Users.FirstOrDefaultAsync(u => u.Id == userId && u.UserType == UserType.Customer, ct) ?? throw new AppException(403, "Not a shopper account");
            var account = await ctx.CustomerAccounts.FirstOrDefaultAsync(c => c.UserId == userId && c.TenantId == tenantId, ct);
            if (account is null)
            {
                account = new CustomerAccount { TenantId = tenantId, UserId = userId, FullName = user.FullName ?? user.Email.Split('@')[0], Phone = user.Phone };
                ctx.CustomerAccounts.Add(account);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, userId, "customer.registered", new { account.Id }));
            }
            else if (!account.IsActive) throw new AppException(403, "This account is disabled in this store");
            return (account.Id, account.FullName);
        }, ct);
        var pair = await _sessions.StartAsync(userId, UserType.Customer, tenantId, ct);
        return new CustomerAuthResult(pair.AccessToken, pair.RefreshToken, accountId, name);
    }
}

/// <summary>
/// Public front page: products on sale across every Active store. Read-only; only Active products of Active stores are shown,
/// so nothing a store has not published (or a suspended store) ever appears. A product is listed only when it sits in one of the
/// platform's fixed categories (<see cref="PlatformCategories"/>). Buying still happens inside one store.
/// </summary>
public sealed class MarketService
{
    private readonly ITenantDb _db;
    public MarketService(ITenantDb db) => _db = db;

    /// <summary>
    /// Active products of Active stores that are filed under one of the platform's fixed categories: the only products a visitor
    /// can ever see here. A product with no category, or with a category outside the list, stays in its store but is not listed.
    /// </summary>
    private static IQueryable<Product> Visible(EcomDbContext ctx)
    {
        var allowed = PlatformCategories.SlugList;
        return ctx.Products.AsNoTracking()
            .Where(x => x.Status == ProductStatus.Active && x.Variants.Any(v => v.IsActive)
                        && ctx.Tenants.Any(t => t.Id == x.TenantId && t.Status == TenantStatus.Active)
                        && ctx.Categories.Any(c => c.Id == x.CategoryId && c.IsActive && allowed.Contains(c.Slug)));
    }

    private static IQueryable<Product> SearchBy(IQueryable<Product> query, string? q)
    {
        if (string.IsNullOrWhiteSpace(q)) return query;
        var like = Paging.FoldedLike(q);
        return query.Where(x => EF.Functions.Like(EF.Functions.Collate(x.Name.Replace("đ", "d").Replace("Đ", "D"), Paging.SearchCollation), like, "\\"));
    }

    /// <summary>A category is matched by slug, so "ao-nam" of every store is one marketplace category.</summary>
    private static IQueryable<Product> InCategory(EcomDbContext ctx, IQueryable<Product> query, string slug) =>
        query.Where(x => ctx.Categories.Any(c => c.Id == x.CategoryId && c.IsActive && c.Slug == slug));

    private static async Task<List<MarketCard>> CardsAsync(EcomDbContext ctx, IQueryable<Product> query, CancellationToken ct)
    {
        var items = await query.Select(x => new MarketCard(x.Id, x.Slug, x.Name,
                x.Variants.Where(v => v.IsActive).Min(v => (long?)v.PriceVnd),
                x.Variants.Any(v => v.IsActive && ctx.InventoryLevels.Any(l => l.VariantId == v.Id && l.OnHand > l.Reserved)),
                ctx.Tenants.Where(t => t.Id == x.TenantId).Select(t => t.Slug).First(),
                ctx.Tenants.Where(t => t.Id == x.TenantId).Select(t => t.Name).First(),
                ctx.ProductImages.Where(i => i.ProductId == x.Id).OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).Select(i => (Guid?)i.Id).FirstOrDefault(),
                ctx.Categories.Where(c => c.Id == x.CategoryId && c.IsActive).Select(c => c.Slug).FirstOrDefault(),
                ctx.Categories.Where(c => c.Id == x.CategoryId && c.IsActive).Select(c => c.Name).FirstOrDefault(),
                x.Description == null ? null : x.Description.Substring(0, 240)))
            .ToListAsync(ct);
        return await EnrichAsync(ctx, items, ct);
    }

    /// <summary>
    /// Adds who sells each product (brand, registered business name, delivered orders of the store) and its star rating, with one grouped
    /// query per fact instead of one per card. Shoppers always see the platform's own name for a category, whatever a store called it.
    /// </summary>
    internal static async Task<List<MarketCard>> EnrichAsync(EcomDbContext ctx, List<MarketCard> items, CancellationToken ct)
    {
        if (items.Count == 0) return items;
        var slugs = items.Select(i => i.StoreSlug).Distinct().ToList();
        var stores = await ctx.Tenants.AsNoTracking().Where(t => slugs.Contains(t.Slug))
            .Select(t => new
            {
                t.Id, t.Slug,
                Brand = ctx.CompanyProfiles.Where(c => c.TenantId == t.Id).Select(c => c.BrandName).FirstOrDefault(),
                Legal = ctx.CompanyProfiles.Where(c => c.TenantId == t.Id).Select(c => c.LegalName).FirstOrDefault(),
            }).ToListAsync(ct);
        var sold = await ReviewsService.OrdersSoldAsync(ctx, stores.Select(s => s.Id).ToList(), ct);
        var ratings = await ReviewsService.RatingsAsync(ctx, items.Select(i => i.Id).ToList(), ct);
        var bySlug = stores.ToDictionary(s => s.Slug);
        return items.Select(c =>
        {
            bySlug.TryGetValue(c.StoreSlug, out var st);
            var (avg, n) = ratings.TryGetValue(c.Id, out var r) ? r : (0d, 0);
            return c with
            {
                CategoryName = PlatformCategories.NameOf(c.CategorySlug) ?? c.CategoryName,
                Snippet = Snip(c.Snippet),
                Brand = string.IsNullOrWhiteSpace(st?.Brand) ? null : st!.Brand,
                LegalName = string.IsNullOrWhiteSpace(st?.Legal) ? null : st!.Legal,
                StoreOrdersSold = st is null ? 0 : sold.GetValueOrDefault(st.Id),
                Rating = avg, ReviewCount = n,
            };
        }).ToList();
    }

    /// <summary>First 140 characters of a description, cut at a word and on one line (so a card stays short).</summary>
    internal static string? Snip(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var one = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        if (one.Length <= 140) return one;
        var cut = one[..140];
        var space = cut.LastIndexOf(' ');
        return (space > 80 ? cut[..space] : cut).TrimEnd(',', ';', ':', '.', ' ') + "…";
    }

    public Task<PageResult<MarketCard>> ProductsAsync(string? q, string? category, string? storeSlug, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InSystemAsync(async ctx =>
        {
            var query = SearchBy(Visible(ctx), q);
            if (!string.IsNullOrWhiteSpace(category)) query = InCategory(ctx, query, category.Trim().ToLowerInvariant());
            if (!string.IsNullOrWhiteSpace(storeSlug))
                query = query.Where(x => ctx.Tenants.Any(t => t.Id == x.TenantId && t.Slug == storeSlug));
            var total = await query.CountAsync(ct);
            var items = await CardsAsync(ctx, query.OrderByDescending(x => x.CreatedAt).Skip((p - 1) * size).Take(size), ct);
            return new PageResult<MarketCard>(items, p, size, total);
        }, ct);
    }

    /// <summary>The platform categories that currently have at least one visible product, biggest first.</summary>
    public Task<List<MarketCategory>> CategoriesAsync(string? q, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var rows = await (from p in SearchBy(Visible(ctx), q)
                              join c in ctx.Categories on p.CategoryId equals (Guid?)c.Id
                              select c.Slug)
                .GroupBy(slug => slug)
                .Select(g => new { Slug = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            return rows
                .Select(r => new MarketCategory(r.Slug, PlatformCategories.NameOf(r.Slug) ?? r.Slug, r.Count))
                .OrderByDescending(c => c.ProductCount).ThenBy(c => c.Name, StringComparer.CurrentCulture)
                .ToList();
        }, ct);

    /// <summary>The front page: one block per category with its newest products (at most 12 blocks).</summary>
    public async Task<List<MarketSection>> SectionsAsync(string? q, int? perSection, CancellationToken ct)
    {
        var take = Math.Clamp(perSection ?? 8, 1, 24);
        var cats = (await CategoriesAsync(q, ct)).Take(12).ToList();
        var sections = new List<MarketSection>();
        foreach (var c in cats)
        {
            var items = await _db.InSystemAsync(ctx =>
                CardsAsync(ctx, InCategory(ctx, SearchBy(Visible(ctx), q), c.Slug).OrderByDescending(x => x.CreatedAt).Take(take), ct), ct);
            sections.Add(new MarketSection(c.Slug, c.Name, c.ProductCount, items));
        }
        return sections;
    }

    /// <summary>Active stores that have at least one product the marketplace can list, with how many orders each has delivered.</summary>
    public Task<List<MarketStore>> StoresAsync(CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var allowed = PlatformCategories.SlugList;
            var rows = await ctx.Tenants.AsNoTracking()
                .Where(t => t.Status == TenantStatus.Active
                            && ctx.Products.Any(p => p.TenantId == t.Id && p.Status == ProductStatus.Active && p.Variants.Any(v => v.IsActive)
                                                     && ctx.Categories.Any(c => c.Id == p.CategoryId && c.IsActive && allowed.Contains(c.Slug))))
                .OrderBy(t => t.Name).Take(200).Select(t => new { t.Id, t.Slug, t.Name }).ToListAsync(ct);
            var sold = await ReviewsService.OrdersSoldAsync(ctx, rows.Select(t => t.Id).ToList(), ct);
            return rows.Select(t => new MarketStore(t.Slug, t.Name, sold.GetValueOrDefault(t.Id))).ToList();
        }, ct);
}

[ApiController, Route("api/market")]
public sealed class MarketController : ControllerBase
{
    private readonly MarketService _svc;
    private readonly ShopperService _shoppers;
    private readonly AccountService _account;
    public MarketController(MarketService svc, ShopperService shoppers, AccountService account) { _svc = svc; _shoppers = shoppers; _account = account; }

    [AllowAnonymous, HttpPost("register"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("register")]
    public async Task<IActionResult> Register(ShopperRegisterRequest dto, CancellationToken ct)
    {
        var result = await _shoppers.RegisterAsync(dto, ct);
        await _account.TrySendVerificationAsync(dto.Email, ct);
        return Ok(result);
    }

    [HttpGet("me"), Authorize]
    public async Task<IActionResult> Me(CancellationToken ct) => Ok(await _shoppers.ProfileAsync(User.UserId(), ct));

    [HttpPatch("me"), Authorize]
    public async Task<IActionResult> UpdateMe(UpdateShopperRequest dto, CancellationToken ct) => Ok(await _shoppers.UpdateAsync(User.UserId(), dto, ct));

    [AllowAnonymous, HttpPost("login"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("login")]
    public async Task<IActionResult> Login(CustomerLoginRequest dto, CancellationToken ct) => Ok(await _shoppers.LoginAsync(dto.Email, dto.Password, ct));

    /// <summary>Needs a shopper token (no store yet); returns a token for the chosen store.</summary>
    [HttpPost("join/{storeSlug}"), Authorize]
    public async Task<IActionResult> Join(string storeSlug, CancellationToken ct)
    {
        if (User.FindFirst("utype")?.Value != nameof(UserType.Customer)) return Forbid();
        return Ok(await _shoppers.JoinAsync(User.UserId(), storeSlug, ct));
    }

    [AllowAnonymous, HttpGet("products")]
    public async Task<IActionResult> Products([FromQuery] string? q, [FromQuery] string? category, [FromQuery] string? store, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.ProductsAsync(q, category, store, page, pageSize, ct));

    [AllowAnonymous, HttpGet("categories")]
    public async Task<IActionResult> Categories([FromQuery] string? q, CancellationToken ct) => Ok(await _svc.CategoriesAsync(q, ct));

    [AllowAnonymous, HttpGet("sections")]
    public async Task<IActionResult> Sections([FromQuery] string? q, [FromQuery] int? perSection, CancellationToken ct) => Ok(await _svc.SectionsAsync(q, perSection, ct));

    /// <summary>The fixed category list of the platform. Public, so the registration page can show which categories a product file may use.</summary>
    [AllowAnonymous, HttpGet("platform-categories")]
    public IActionResult PlatformCategoryList() => Ok(PlatformCategories.All);

    [AllowAnonymous, HttpGet("stores")]
    public async Task<IActionResult> Stores(CancellationToken ct) => Ok(await _svc.StoresAsync(ct));
}
