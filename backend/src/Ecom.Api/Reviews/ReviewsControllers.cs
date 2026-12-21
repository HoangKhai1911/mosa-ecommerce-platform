using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecom.Api.Reviews;

/// <summary>Public: the reviews of a product, the store's public profile and the shoppers' photos and videos. Addressed by store slug.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/store/{storeSlug}")]
public sealed class PublicReviewsController : ControllerBase
{
    private readonly ReviewsService _svc;
    public PublicReviewsController(ReviewsService svc) => _svc = svc;

    [HttpGet("products/{productSlug}/reviews")]
    public async Task<IActionResult> List(string storeSlug, string productSlug, [FromQuery] int? rating, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.ListAsync(storeSlug, productSlug, rating, page, pageSize, ct));

    [HttpGet("profile")]
    public async Task<IActionResult> Profile(string storeSlug, CancellationToken ct) => Ok(await _svc.StoreProfileAsync(storeSlug, ct));

    /// <summary>A review's photo or video. Range requests are enabled so a browser can play and skip around in a video.</summary>
    [HttpGet("reviews/media/{mediaId:guid}")]
    public async Task<IActionResult> Media(string storeSlug, Guid mediaId, CancellationToken ct)
    {
        var (content, type) = await _svc.OpenPublicAsync(storeSlug, mediaId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "public, max-age=86400";
        return File(content, type, enableRangeProcessing: true);
    }
}

/// <summary>The signed-in shopper writes and removes their own reviews. Requires a customer token for an Active store.</summary>
[ApiController]
[Route("api/my/reviews")]
[RequireCustomer, RequireActiveTenant]
public sealed class CustomerReviewsController : ControllerBase
{
    private readonly ReviewsService _svc;
    public CustomerReviewsController(ReviewsService svc) => _svc = svc;

    /// <summary>What the shopper can still review for this product (delivered order lines) and what they already wrote.</summary>
    [HttpGet("product/{productSlug}")]
    public async Task<IActionResult> Mine(string productSlug, CancellationToken ct) =>
        Ok(await _svc.MineAsync(User.RequireTenantId(), User.UserId(), productSlug, ct));

    /// <summary>Multipart form: orderItemId, rating, comment and up to 6 photos or one video (files).</summary>
    [HttpPost, EnableRateLimiting("review"), RequestSizeLimit(28 * 1024 * 1024)]
    public async Task<IActionResult> Create([FromForm] CreateReviewRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _svc.DeleteMineAsync(User.RequireTenantId(), User.UserId(), id, ct);
        return NoContent();
    }
}

/// <summary>
/// Back office. Reading and answering reviews uses the customer-chat permission (whoever talks to shoppers answers their reviews);
/// hiding a review uses the product-edit permission. No new permission is introduced, so existing roles keep working.
/// </summary>
[ApiController]
[Route("api/reviews")]
public sealed class StaffReviewsController : ControllerBase
{
    private readonly ReviewsService _svc;
    public StaffReviewsController(ReviewsService svc) => _svc = svc;

    [HttpGet, RequirePermissions("chat.reply")]
    public async Task<IActionResult> List([FromQuery] ReviewStatus? status, [FromQuery] int? rating, [FromQuery] bool? unreplied, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.ListForStaffAsync(User.RequireTenantId(), status, rating, unreplied, page, pageSize, ct));

    [HttpPost("{id:guid}/reply"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> Reply(Guid id, ReplyReviewRequest dto, CancellationToken ct)
    {
        await _svc.ReplyAsync(User.RequireTenantId(), User.UserId(), id, dto.Text, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/visibility"), RequirePermissions("product.write")]
    public async Task<IActionResult> Visibility(Guid id, HideReviewRequest dto, CancellationToken ct)
    {
        await _svc.SetHiddenAsync(User.RequireTenantId(), User.UserId(), id, dto.Hidden, ct);
        return NoContent();
    }

    [HttpGet("media/{mediaId:guid}"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> Media(Guid mediaId, CancellationToken ct)
    {
        var (content, type) = await _svc.OpenForStaffAsync(User.RequireTenantId(), mediaId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(content, type, enableRangeProcessing: true);
    }
}
