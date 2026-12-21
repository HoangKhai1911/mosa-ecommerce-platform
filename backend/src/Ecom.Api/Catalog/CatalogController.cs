using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Ecom.Api.Catalog;

// Staff catalog. Works for non-active stores too, so owners can prepare the shop while it is under review.
[ApiController]
[Route("api/catalog")]
public sealed class CatalogController : ControllerBase
{
    private readonly CatalogService _svc;
    public CatalogController(CatalogService svc) => _svc = svc;

    [HttpGet("categories"), RequirePermissions("product.read")]
    public async Task<IActionResult> Categories(CancellationToken ct) => Ok(await _svc.ListCategoriesAsync(User.RequireTenantId(), ct));

    /// <summary>The fixed category list of the platform, in display order. Stores pick from it; they cannot add their own.</summary>
    [HttpGet("platform-categories"), RequirePermissions("product.read")]
    public IActionResult PlatformCategoryList() => Ok(PlatformCategories.All);

    [HttpPost("categories"), RequirePermissions("product.write")]
    public async Task<IActionResult> CreateCategory(CreateCategoryRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateCategoryAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPatch("categories/{id:guid}"), RequirePermissions("product.write")]
    public async Task<IActionResult> UpdateCategory(Guid id, UpdateCategoryRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateCategoryAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));

    [HttpDelete("categories/{id:guid}"), RequirePermissions("product.write")]
    public async Task<IActionResult> DeleteCategory(Guid id, CancellationToken ct)
    {
        await _svc.DeleteCategoryAsync(User.RequireTenantId(), User.UserId(), id, ct);
        return NoContent();
    }

    [HttpGet("products"), RequirePermissions("product.read")]
    public async Task<IActionResult> Products([FromQuery] string? q, [FromQuery] ProductStatus? status, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.ListProductsAsync(User.RequireTenantId(), q, status, page, pageSize, ct));

    [HttpGet("products/{id:guid}"), RequirePermissions("product.read")]
    public async Task<IActionResult> Product(Guid id, CancellationToken ct) => Ok(await _svc.GetProductAsync(User.RequireTenantId(), id, ct));

    [HttpPost("products"), RequirePermissions("product.write")]
    public async Task<IActionResult> CreateProduct(CreateProductRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateProductAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPatch("products/{id:guid}"), RequirePermissions("product.write")]
    public async Task<IActionResult> UpdateProduct(Guid id, UpdateProductRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateProductAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));

    [HttpPost("products/{id:guid}/variants"), RequirePermissions("product.write")]
    public async Task<IActionResult> AddVariant(Guid id, VariantInput dto, CancellationToken ct) =>
        Ok(await _svc.AddVariantAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));

    [HttpPatch("products/{id:guid}/variants/{variantId:guid}"), RequirePermissions("product.write")]
    public async Task<IActionResult> UpdateVariant(Guid id, Guid variantId, UpdateVariantRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateVariantAsync(User.RequireTenantId(), User.UserId(), id, variantId, dto, ct));
}
