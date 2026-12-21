using Ecom.Api.Common;
using Ecom.Api.Payments;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecom.Api.Storefront;

/// <summary>Public endpoints, addressed by store slug. No tenant id is ever accepted from the client.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/store/{storeSlug}")]
public sealed class StorefrontController : ControllerBase
{
    private readonly StorefrontService _store;
    private readonly CustomersService _customers;
    private readonly StoreResolver _stores;
    private readonly ITenantDb _db;
    private readonly Ecom.Api.Auth.AccountService _account;

    private readonly Ecom.Api.Reviews.ReviewsService _reviews;

    public StorefrontController(StorefrontService store, CustomersService customers, StoreResolver stores, ITenantDb db, Ecom.Api.Auth.AccountService account, Ecom.Api.Reviews.ReviewsService reviews)
    {
        _reviews = reviews;
        _account = account;
        _stores = stores;
        _db = db;
        _store = store;
        _customers = customers;
    }

    /// <summary>Public store header data: display name, registered business name, delivered orders and the average star rating.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Info(string storeSlug, CancellationToken ct)
    {
        var p = await _reviews.StoreProfileAsync(storeSlug, ct);
        return Ok(new { slug = p.Slug, name = p.Name, brand = p.Brand, legalName = p.LegalName, ordersSold = p.OrdersSold, rating = p.Rating, reviewCount = p.ReviewCount });
    }

    /// <summary>
    /// Product cards (picture, price, rating) for up to 6 products of this store by slug, in the order asked, plus who sells them.
    /// Used by the assistant's chat window; a slug that is not an Active product of the store is left out.
    /// </summary>
    [HttpGet("products/cards")]
    public async Task<IActionResult> Cards(string storeSlug, [FromQuery] string? slugs, CancellationToken ct)
    {
        var wanted = (slugs ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length <= 100 && x.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')).Distinct().Take(6).ToList();
        var items = await _store.CardsAsync(storeSlug, wanted, ct);
        return Ok(new { store = await _reviews.StoreProfileAsync(storeSlug, ct), items });
    }

    [HttpGet("categories")]
    public async Task<IActionResult> Categories(string storeSlug, CancellationToken ct) => Ok(await _store.CategoriesAsync(storeSlug, ct));

    [HttpGet("products")]
    public async Task<IActionResult> Products(string storeSlug, [FromQuery] string? q, [FromQuery] string? category, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _store.ProductsAsync(storeSlug, q, category, page, pageSize, ct));

    [HttpGet("products/{productSlug}")]
    public async Task<IActionResult> Product(string storeSlug, string productSlug, CancellationToken ct) =>
        Ok(await _store.ProductAsync(storeSlug, productSlug, ct));

    /// <summary>Which payment methods this store accepts right now (cod is always available).</summary>
    [HttpGet("payment-methods")]
    public async Task<IActionResult> PaymentMethods(string storeSlug, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        var providers = await _db.InTenantAsync(tid, ctx => PaymentsService.ActiveProvidersAsync(ctx, ct), ct);
        return Ok(new { cod = true, online = providers.Select(p => p.ToString()).ToList() });
    }

    [EnableRateLimiting("register")]
    [HttpPost("auth/register")]
    public async Task<IActionResult> Register(string storeSlug, CustomerRegisterRequest dto, CancellationToken ct)
    {
        var result = await _customers.RegisterAsync(storeSlug, dto, ct);
        await _account.TrySendVerificationAsync(dto.Email, ct);
        return Ok(result);
    }

    /// <summary>Always answers 204, whether or not this email has an account at the store.</summary>
    [EnableRateLimiting("forgot")]
    [HttpPost("auth/forgot-password")]
    public async Task<IActionResult> ForgotPassword(string storeSlug, Ecom.Api.Auth.ForgotPasswordRequest dto, CancellationToken ct)
    {
        await _account.RequestResetAsync(dto.Email, storeSlug, ct);
        return NoContent();
    }

    [EnableRateLimiting("login")]
    [HttpPost("auth/login")]
    public async Task<IActionResult> Login(string storeSlug, CustomerLoginRequest dto, CancellationToken ct) =>
        Ok(await _customers.LoginAsync(storeSlug, dto, ct));
}
