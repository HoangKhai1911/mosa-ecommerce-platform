using Ecom.Api.Common;
using Ecom.Api.Storage;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Catalog;

public sealed record ProductImageDto(Guid Id, int SortOrder);

/// <summary>Product photos: JPEG, PNG or WebP up to 3 MB, at most 6 per product. The file type is read from the bytes, not trusted from the client.</summary>
public sealed class ProductImagesService
{
    public const int MaxPerProduct = 6;
    private const long MaxBytes = 3 * 1024 * 1024;

    private readonly ITenantDb _db;
    private readonly IFileStore _files;
    private readonly StoreResolver _stores;

    public ProductImagesService(ITenantDb db, IFileStore files, StoreResolver stores) { _db = db; _files = files; _stores = stores; }

    private static (string Ext, string Type)? Sniff(byte[] h)
    {
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return (".jpg", "image/jpeg");
        if (h.Length >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return (".png", "image/png");
        if (h.Length >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return (".webp", "image/webp");
        return null;
    }

    public Task<List<ProductImageDto>> ListAsync(Guid tenantId, Guid productId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, ctx => ctx.ProductImages.AsNoTracking().Where(i => i.ProductId == productId)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).Select(i => new ProductImageDto(i.Id, i.SortOrder)).ToListAsync(ct), ct);

    public async Task<ProductImageDto> AddAsync(Guid tenantId, Guid actor, Guid productId, IFormFile file, CancellationToken ct)
    {
        if (file.Length is 0 or > MaxBytes) throw new AppException(400, "The image must be between 1 byte and 3 MB");
        await using var stream = file.OpenReadStream();
        var head = new byte[12];
        var read = await stream.ReadAsync(head.AsMemory(0, 12), ct);
        var kind = Sniff(head[..read]) ?? throw new AppException(400, "Only JPEG, PNG or WebP images are accepted");
        stream.Position = 0;

        var sort = await _db.InTenantAsync(tenantId, async ctx =>
        {
            if (!await ctx.Products.AnyAsync(p => p.Id == productId, ct)) throw new AppException(404, "Product not found");
            var n = await ctx.ProductImages.CountAsync(i => i.ProductId == productId, ct);
            if (n >= MaxPerProduct) throw new AppException(409, $"At most {MaxPerProduct} images per product");
            return n;
        }, ct);

        var key = await _files.SaveAsync($"products/{tenantId:N}", kind.Ext, stream, ct);
        try
        {
            return await _db.InTenantAsync(tenantId, ctx =>
            {
                var img = new ProductImage { TenantId = tenantId, ProductId = productId, FileKey = key, ContentType = kind.Type, SizeBytes = (int)file.Length, SortOrder = sort };
                ctx.ProductImages.Add(img);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "product.image_added", new { productId, imageId = img.Id }));
                return Task.FromResult(new ProductImageDto(img.Id, img.SortOrder));
            }, ct);
        }
        catch { await _files.DeleteAsync(key, ct); throw; }
    }

    public async Task DeleteAsync(Guid tenantId, Guid actor, Guid productId, Guid imageId, CancellationToken ct)
    {
        var key = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var img = await ctx.ProductImages.FirstOrDefaultAsync(i => i.Id == imageId && i.ProductId == productId, ct) ?? throw new AppException(404, "Image not found");
            ctx.ProductImages.Remove(img);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "product.image_removed", new { productId, imageId }));
            return img.FileKey;
        }, ct);
        await _files.DeleteAsync(key, ct);
    }

    /// <summary>Back office preview, works for draft products too.</summary>
    public async Task<(Stream Content, string ContentType)> OpenForStaffAsync(Guid tenantId, Guid productId, Guid imageId, CancellationToken ct)
    {
        var img = await _db.InTenantAsync(tenantId, ctx => ctx.ProductImages.AsNoTracking().Where(i => i.Id == imageId && i.ProductId == productId)
            .Select(i => new { i.FileKey, i.ContentType }).FirstOrDefaultAsync(ct), ct) ?? throw new AppException(404, "Image not found");
        var s = await _files.OpenAsync(img.FileKey, ct) ?? throw new AppException(404, "Image not found");
        return (s, img.ContentType);
    }

    /// <summary>Public: only images of Active products in Active stores.</summary>
    public async Task<(Stream Content, string ContentType)> OpenPublicAsync(string storeSlug, Guid imageId, CancellationToken ct)
    {
        var tenantId = await _stores.ResolveAsync(storeSlug, ct);
        var img = await _db.InTenantAsync(tenantId, ctx => ctx.ProductImages.AsNoTracking()
            .Where(i => i.Id == imageId && ctx.Products.Any(p => p.Id == i.ProductId && p.Status == ProductStatus.Active))
            .Select(i => new { i.FileKey, i.ContentType }).FirstOrDefaultAsync(ct), ct) ?? throw new AppException(404, "Image not found");
        var s = await _files.OpenAsync(img.FileKey, ct) ?? throw new AppException(404, "Image not found");
        return (s, img.ContentType);
    }
}

public sealed class UploadImageRequest { public IFormFile? File { get; init; } }

[ApiController, Route("api")]
public sealed class ProductImagesController : ControllerBase
{
    private readonly ProductImagesService _svc;
    public ProductImagesController(ProductImagesService svc) => _svc = svc;

    [HttpGet("catalog/products/{productId:guid}/images"), RequirePermissions("product.read")]
    public async Task<IActionResult> List(Guid productId, CancellationToken ct) => Ok(await _svc.ListAsync(User.RequireTenantId(), productId, ct));

    [HttpPost("catalog/products/{productId:guid}/images"), RequirePermissions("product.write"), RequestSizeLimit(4 * 1024 * 1024)]
    public async Task<IActionResult> Add(Guid productId, [FromForm] UploadImageRequest dto, CancellationToken ct) =>
        Ok(await _svc.AddAsync(User.RequireTenantId(), User.UserId(), productId, dto.File ?? throw new AppException(400, "Choose an image"), ct));

    [HttpDelete("catalog/products/{productId:guid}/images/{imageId:guid}"), RequirePermissions("product.write")]
    public async Task<IActionResult> Delete(Guid productId, Guid imageId, CancellationToken ct)
    {
        await _svc.DeleteAsync(User.RequireTenantId(), User.UserId(), productId, imageId, ct);
        return NoContent();
    }

    [HttpGet("catalog/products/{productId:guid}/images/{imageId:guid}/file"), RequirePermissions("product.read")]
    public async Task<IActionResult> StaffFile(Guid productId, Guid imageId, CancellationToken ct)
    {
        var (content, type) = await _svc.OpenForStaffAsync(User.RequireTenantId(), productId, imageId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(content, type);
    }

    [AllowAnonymous, HttpGet("store/{storeSlug}/images/{imageId:guid}")]
    public async Task<IActionResult> Public(string storeSlug, Guid imageId, CancellationToken ct)
    {
        var (content, type) = await _svc.OpenPublicAsync(storeSlug, imageId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "public, max-age=86400";
        return File(content, type);
    }
}
