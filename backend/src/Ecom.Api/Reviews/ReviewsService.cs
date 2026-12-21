using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Api.Storage;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Reviews;

public sealed record ReviewMediaDto(Guid Id, string Kind);
public sealed record ReviewDto(Guid Id, int Rating, string? Comment, string Author, string? Variant, DateTime CreatedAt,
    IReadOnlyList<ReviewMediaDto> Media, string? ReplyText, DateTime? RepliedAt);
/// <summary>Histogram[0] is the number of 1-star reviews, Histogram[4] the number of 5-star reviews.</summary>
public sealed record ReviewSummary(double Average, int Count, IReadOnlyList<int> Histogram);
public sealed record ReviewList(ReviewSummary Summary, IReadOnlyList<ReviewDto> Items, int Page, int PageSize, int Total);
public sealed record ReviewableItem(Guid OrderItemId, string OrderNumber, string VariantName, DateTime DeliveredAt);
public sealed record MyReviewState(IReadOnlyList<ReviewableItem> Reviewable, IReadOnlyList<ReviewDto> Mine);
/// <summary>Public facts about a store: its names, how many orders it has delivered and how shoppers rate it.</summary>
public sealed record StoreProfile(string Slug, string Name, string? LegalName, int OrdersSold, double Rating, int ReviewCount, string? Brand = null);
public sealed record StaffReviewRow(Guid Id, string ProductName, string ProductSlug, string Customer, int Rating, string? Comment, string? Variant,
    DateTime CreatedAt, ReviewStatus Status, IReadOnlyList<ReviewMediaDto> Media, string? ReplyText, DateTime? RepliedAt);

public sealed class CreateReviewRequest
{
    [Required] public Guid OrderItemId { get; init; }
    [Range(1, 5)] public int Rating { get; init; }
    [MaxLength(2000)] public string? Comment { get; init; }
    /// <summary>Either up to 6 photos or one video of at most 15 seconds.</summary>
    public List<IFormFile>? Files { get; init; }
}

public sealed class ReplyReviewRequest { [MaxLength(1000)] public string? Text { get; init; } }
public sealed class HideReviewRequest { public bool Hidden { get; init; } }

/// <summary>
/// Star ratings and comments. Only a shopper whose order was delivered can review a product in it, once per order line.
/// A review may carry up to 6 photos or one video of at most 15 seconds; the file type and the video length are read from the bytes.
/// The store can answer a review in public or hide it; hidden reviews leave the product page and the averages.
/// </summary>
public sealed class ReviewsService
{
    public const int MaxPhotos = 6;
    public const long MaxPhotoBytes = 3 * 1024 * 1024;
    public const long MaxVideoBytes = 25 * 1024 * 1024;
    /// <summary>The limit is 15 seconds; phones often write 15.02 s for a "15 second" clip, so a little slack is allowed.</summary>
    public const double MaxVideoSeconds = 15.5;

    private readonly ITenantDb _db;
    private readonly IFileStore _files;
    private readonly StoreResolver _stores;

    public ReviewsService(ITenantDb db, IFileStore files, StoreResolver stores) { _db = db; _files = files; _stores = stores; }

    // ---------------------------------------------------------------- numbers shown on cards (marketplace, storefront, assistant)

    /// <summary>Average stars (one decimal) and number of visible reviews for each of the given products. Products without reviews are absent.</summary>
    public static async Task<Dictionary<Guid, (double Average, int Count)>> RatingsAsync(EcomDbContext ctx, IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return new Dictionary<Guid, (double, int)>();
        var rows = await ctx.ProductReviews.AsNoTracking()
            .Where(r => productIds.Contains(r.ProductId) && r.Status == ReviewStatus.Visible)
            .GroupBy(r => r.ProductId)
            .Select(g => new { g.Key, N = g.Count(), Avg = g.Average(r => (double)r.Rating) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => (Math.Round(r.Avg, 1), r.N));
    }

    /// <summary>Delivered orders per store: what the public calls "orders sold". Stores without any are absent.</summary>
    public static async Task<Dictionary<Guid, int>> OrdersSoldAsync(EcomDbContext ctx, IReadOnlyCollection<Guid> tenantIds, CancellationToken ct)
    {
        if (tenantIds.Count == 0) return new Dictionary<Guid, int>();
        var rows = await ctx.Orders.AsNoTracking()
            .Where(o => tenantIds.Contains(o.TenantId) && o.Status == OrderStatus.Delivered)
            .GroupBy(o => o.TenantId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => r.N);
    }

    // ---------------------------------------------------------------- public reading

    /// <summary>"Nguyễn Văn An" becomes "N*** An": enough for a shopper to recognise their own review, not enough to identify them.</summary>
    public static string MaskName(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return "***";
        if (parts.Length == 1) return parts[0][0] + "***";
        return parts[0][0] + "*** " + parts[^1];
    }

    private static ReviewSummary Summarize(IReadOnlyList<(int Rating, int N)> grouped)
    {
        var hist = new int[5];
        foreach (var (rating, n) in grouped)
            if (rating is >= 1 and <= 5) hist[rating - 1] += n;
        var count = hist.Sum();
        var sum = 0.0;
        for (var i = 0; i < 5; i++) sum += (i + 1) * hist[i];
        return new ReviewSummary(count == 0 ? 0 : Math.Round(sum / count, 1), count, hist);
    }

    /// <summary>The public reviews of one product, newest first, with the summary of all its visible reviews.</summary>
    public async Task<ReviewList> ListAsync(string storeSlug, string productSlug, int? rating, int? page, int? pageSize, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        var (p, size) = Paging.Normalize(page, pageSize, 30);
        return await _db.InTenantAsync(tid, async ctx =>
        {
            var productId = await ctx.Products.AsNoTracking().Where(x => x.Slug == productSlug && x.Status == ProductStatus.Active)
                .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct) ?? throw new AppException(404, "Product not found");
            var visible = ctx.ProductReviews.AsNoTracking().Where(r => r.ProductId == productId && r.Status == ReviewStatus.Visible);
            var grouped = (await visible.GroupBy(r => r.Rating).Select(g => new { Rating = g.Key, N = g.Count() }).ToListAsync(ct))
                .Select(g => (g.Rating, g.N)).ToList();
            var summary = Summarize(grouped);
            var filtered = (rating is >= 1 and <= 5) ? visible.Where(r => r.Rating == rating) : visible;
            var total = await filtered.CountAsync(ct);
            var rows = await filtered.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).Skip((p - 1) * size).Take(size)
                .Select(r => new
                {
                    r.Id, r.Rating, r.Comment, r.CreatedAt, r.ReplyText, r.RepliedAt,
                    Name = ctx.CustomerAccounts.Where(a => a.Id == r.CustomerAccountId).Select(a => a.FullName).FirstOrDefault(),
                    Variant = ctx.OrderItems.Where(i => i.Id == r.OrderItemId).Select(i => i.VariantName).FirstOrDefault(),
                }).ToListAsync(ct);
            var media = await MediaOfAsync(ctx, rows.Select(r => r.Id).ToList(), ct);
            var items = rows.Select(r => new ReviewDto(r.Id, r.Rating, r.Comment, MaskName(r.Name), r.Variant, r.CreatedAt,
                media.GetValueOrDefault(r.Id) ?? new List<ReviewMediaDto>(), r.ReplyText, r.RepliedAt)).ToList();
            return new ReviewList(summary, items, p, size, total);
        }, ct);
    }

    private static async Task<Dictionary<Guid, List<ReviewMediaDto>>> MediaOfAsync(EcomDbContext ctx, List<Guid> reviewIds, CancellationToken ct)
    {
        if (reviewIds.Count == 0) return new Dictionary<Guid, List<ReviewMediaDto>>();
        var rows = await ctx.ReviewMedia.AsNoTracking().Where(m => reviewIds.Contains(m.ReviewId))
            .OrderBy(m => m.SortOrder).ThenBy(m => m.CreatedAt).Select(m => new { m.ReviewId, m.Id, m.Kind }).ToListAsync(ct);
        return rows.GroupBy(m => m.ReviewId).ToDictionary(g => g.Key, g => g.Select(m => new ReviewMediaDto(m.Id, m.Kind == ReviewMediaKind.Video ? "video" : "image")).ToList());
    }

    /// <summary>Public profile of a store: names, delivered orders (what "orders sold" means) and the average of its visible reviews.</summary>
    public async Task<StoreProfile> StoreProfileAsync(string storeSlug, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        return await _db.InTenantAsync(tid, async ctx =>
        {
            var name = await ctx.Tenants.AsNoTracking().Where(t => t.Id == tid).Select(t => t.Name).FirstAsync(ct);
            var names = await ctx.CompanyProfiles.AsNoTracking().Where(c => c.TenantId == tid).Select(c => new { c.LegalName, c.BrandName }).FirstOrDefaultAsync(ct);
            var legal = names?.LegalName;
            var sold = await ctx.Orders.CountAsync(o => o.TenantId == tid && o.Status == OrderStatus.Delivered, ct);
            var grouped = (await ctx.ProductReviews.AsNoTracking().Where(r => r.TenantId == tid && r.Status == ReviewStatus.Visible)
                    .GroupBy(r => r.Rating).Select(g => new { Rating = g.Key, N = g.Count() }).ToListAsync(ct))
                .Select(g => (g.Rating, g.N)).ToList();
            var s = Summarize(grouped);
            return new StoreProfile(storeSlug, name, string.IsNullOrWhiteSpace(legal) ? null : legal, sold, s.Average, s.Count,
                string.IsNullOrWhiteSpace(names?.BrandName) ? null : names!.BrandName);
        }, ct);
    }

    /// <summary>A review's photo or video. Public only while the review is visible and its product is on sale in an Active store.</summary>
    public async Task<(Stream Content, string ContentType)> OpenPublicAsync(string storeSlug, Guid mediaId, CancellationToken ct)
    {
        var tid = await _stores.ResolveAsync(storeSlug, ct);
        var m = await _db.InTenantAsync(tid, ctx => ctx.ReviewMedia.AsNoTracking()
            .Where(x => x.Id == mediaId
                        && ctx.ProductReviews.Any(r => r.Id == x.ReviewId && r.Status == ReviewStatus.Visible
                            && ctx.Products.Any(p => p.Id == r.ProductId && p.Status == ProductStatus.Active)))
            .Select(x => new { x.FileKey, x.ContentType }).FirstOrDefaultAsync(ct), ct) ?? throw new AppException(404, "File not found");
        var s = await _files.OpenAsync(m.FileKey, ct) ?? throw new AppException(404, "File not found");
        return (s, m.ContentType);
    }

    // ---------------------------------------------------------------- the shopper

    /// <summary>Which of the shopper's delivered order lines for this product can still be reviewed, and the reviews they already wrote.</summary>
    public Task<MyReviewState> MineAsync(Guid tenantId, Guid userId, string productSlug, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var accountId = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var productId = await ctx.Products.AsNoTracking().Where(x => x.Slug == productSlug && x.Status == ProductStatus.Active)
                .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct) ?? throw new AppException(404, "Product not found");
            var reviewable = await (from i in ctx.OrderItems
                                    join o in ctx.Orders on i.OrderId equals o.Id
                                    join v in ctx.Variants on i.VariantId equals v.Id
                                    where o.CustomerAccountId == accountId && o.Status == OrderStatus.Delivered && v.ProductId == productId
                                          && !ctx.ProductReviews.Any(r => r.OrderItemId == i.Id)
                                    orderby o.CreatedAt descending
                                    select new ReviewableItem(i.Id, o.Number, i.VariantName, o.UpdatedAt)).ToListAsync(ct);
            var rows = await ctx.ProductReviews.AsNoTracking().Where(r => r.ProductId == productId && r.CustomerAccountId == accountId)
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => new
                {
                    r.Id, r.Rating, r.Comment, r.CreatedAt, r.ReplyText, r.RepliedAt,
                    Name = ctx.CustomerAccounts.Where(a => a.Id == r.CustomerAccountId).Select(a => a.FullName).FirstOrDefault(),
                    Variant = ctx.OrderItems.Where(i => i.Id == r.OrderItemId).Select(i => i.VariantName).FirstOrDefault(),
                }).ToListAsync(ct);
            var media = await MediaOfAsync(ctx, rows.Select(r => r.Id).ToList(), ct);
            var mine = rows.Select(r => new ReviewDto(r.Id, r.Rating, r.Comment, MaskName(r.Name), r.Variant, r.CreatedAt,
                media.GetValueOrDefault(r.Id) ?? new List<ReviewMediaDto>(), r.ReplyText, r.RepliedAt)).ToList();
            return new MyReviewState(reviewable, mine);
        }, ct);

    private sealed record Upload(IFormFile File, ReviewMediaKind Kind, string Ext, string Type, int? DurationMs);

    /// <summary>Checks every file by its bytes: photo type and size, or one MP4/MOV video of at most 15 seconds. Nothing is stored yet.</summary>
    private static async Task<List<Upload>> InspectAsync(IReadOnlyList<IFormFile> files, CancellationToken ct)
    {
        var result = new List<Upload>();
        if (files.Count == 0) return result;

        // First pass: what is each file? (decided from its first bytes only)
        var kinds = new List<(IFormFile File, bool Video)>();
        foreach (var f in files)
        {
            if (f.Length == 0) throw new AppException(400, "An attached file is empty");
            var head = await ReadHeadAsync(f, ct);
            kinds.Add((f, MediaProbe.SniffImage(head) is null && MediaProbe.LooksLikeVideo(head)));
        }
        var videos = kinds.Count(k => k.Video);
        if (videos > 0 && kinds.Count > 1) throw new AppException(400, "Add either up to 6 photos or one video, not both");
        if (videos == 0 && kinds.Count > MaxPhotos) throw new AppException(400, $"A review can have at most {MaxPhotos} photos");

        // Second pass: size, exact type and (for a video) the real length.
        foreach (var (file, isVideo) in kinds)
        {
            if (isVideo)
            {
                if (file.Length > MaxVideoBytes) throw new AppException(400, "The video must be 25 MB or smaller");
                await using var raw = file.OpenReadStream();
                Stream seekable = raw;
                MemoryStream? copy = null;
                if (!raw.CanSeek)
                {
                    copy = new MemoryStream((int)file.Length);
                    await raw.CopyToAsync(copy, ct);
                    seekable = copy;
                }
                try
                {
                    var info = MediaProbe.ReadVideo(seekable) ?? throw new AppException(400, "Only MP4 or MOV videos are accepted, and the video length must be readable");
                    if (info.Seconds > MaxVideoSeconds) throw new AppException(400, "The video must be 15 seconds or shorter");
                    result.Add(new Upload(file, ReviewMediaKind.Video, info.Extension, info.ContentType, (int)Math.Round(info.Seconds * 1000)));
                }
                finally { copy?.Dispose(); }
            }
            else
            {
                if (file.Length > MaxPhotoBytes) throw new AppException(400, "Each photo must be 3 MB or smaller");
                var kind = MediaProbe.SniffImage(await ReadHeadAsync(file, ct)) ?? throw new AppException(400, "Only JPEG, PNG or WebP images are accepted");
                result.Add(new Upload(file, ReviewMediaKind.Image, kind.Ext, kind.Type, null));
            }
        }
        return result;
    }

    private static async Task<byte[]> ReadHeadAsync(IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var buffer = new byte[12];
        var read = await stream.ReadAtLeastAsync(buffer.AsMemory(), buffer.Length, throwOnEndOfStream: false, ct);
        return buffer[..read];
    }

    /// <summary>Writes a review for one delivered order line of the signed-in shopper.</summary>
    public async Task<ReviewDto> CreateAsync(Guid tenantId, Guid userId, CreateReviewRequest dto, CancellationToken ct)
    {
        if (dto.Rating is < 1 or > 5) throw new AppException(400, "Rating must be between 1 and 5");
        var comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim();
        var uploads = await InspectAsync(dto.Files ?? new List<IFormFile>(), ct);

        // 1) Is this order line the shopper's, delivered, and not reviewed yet? (a short read-only check before any file is stored)
        var target = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var accountId = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var line = await (from i in ctx.OrderItems
                              join o in ctx.Orders on i.OrderId equals o.Id
                              join v in ctx.Variants on i.VariantId equals v.Id
                              where i.Id == dto.OrderItemId && o.CustomerAccountId == accountId
                              select new { OrderStatus = o.Status, v.ProductId }).FirstOrDefaultAsync(ct)
                       ?? throw new AppException(404, "Order item not found");
            if (line.OrderStatus != OrderStatus.Delivered) throw new AppException(409, "Only delivered orders can be reviewed");
            if (await ctx.ProductReviews.AnyAsync(r => r.OrderItemId == dto.OrderItemId, ct)) throw new AppException(409, "This order item has already been reviewed");
            return new { AccountId = accountId, line.ProductId };
        }, ct);

        // 2) Store the files, then the rows. A failure removes the files again.
        var saved = new List<(Upload Up, string Key)>();
        try
        {
            foreach (var up in uploads)
            {
                await using var stream = up.File.OpenReadStream();
                saved.Add((up, await _files.SaveAsync($"reviews/{tenantId:N}", up.Ext, stream, ct)));
            }
            var review = new ProductReview
            {
                TenantId = tenantId, ProductId = target.ProductId, OrderItemId = dto.OrderItemId,
                CustomerAccountId = target.AccountId, Rating = dto.Rating, Comment = comment,
            };
            await _db.InTenantAsync(tenantId, ctx =>
            {
                ctx.ProductReviews.Add(review);
                for (var i = 0; i < saved.Count; i++)
                    ctx.ReviewMedia.Add(new ReviewMedia
                    {
                        TenantId = tenantId, ReviewId = review.Id, Kind = saved[i].Up.Kind, FileKey = saved[i].Key,
                        ContentType = saved[i].Up.Type, SizeBytes = (int)saved[i].Up.File.Length, DurationMs = saved[i].Up.DurationMs, SortOrder = i,
                    });
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, userId, "review.created", new { reviewId = review.Id, review.ProductId, review.Rating, media = saved.Count }));
                return Task.FromResult(true);
            }, ct);
            return await GetOwnAsync(tenantId, review.Id, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e))
        {
            await DeleteFilesAsync(saved.Select(s => s.Key), ct);
            throw new AppException(409, "This order item has already been reviewed");
        }
        catch
        {
            await DeleteFilesAsync(saved.Select(s => s.Key), ct);
            throw;
        }
    }

    private Task<ReviewDto> GetOwnAsync(Guid tenantId, Guid reviewId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var r = await ctx.ProductReviews.AsNoTracking().Where(x => x.Id == reviewId)
                .Select(x => new
                {
                    x.Id, x.Rating, x.Comment, x.CreatedAt, x.ReplyText, x.RepliedAt,
                    Name = ctx.CustomerAccounts.Where(a => a.Id == x.CustomerAccountId).Select(a => a.FullName).FirstOrDefault(),
                    Variant = ctx.OrderItems.Where(i => i.Id == x.OrderItemId).Select(i => i.VariantName).FirstOrDefault(),
                }).FirstAsync(ct);
            var media = await MediaOfAsync(ctx, new List<Guid> { reviewId }, ct);
            return new ReviewDto(r.Id, r.Rating, r.Comment, MaskName(r.Name), r.Variant, r.CreatedAt, media.GetValueOrDefault(reviewId) ?? new List<ReviewMediaDto>(), r.ReplyText, r.RepliedAt);
        }, ct);

    /// <summary>A shopper can remove their own review (and its files).</summary>
    public async Task DeleteMineAsync(Guid tenantId, Guid userId, Guid reviewId, CancellationToken ct)
    {
        var keys = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var accountId = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var review = await ctx.ProductReviews.FirstOrDefaultAsync(r => r.Id == reviewId && r.CustomerAccountId == accountId, ct)
                         ?? throw new AppException(404, "Review not found");
            var media = await ctx.ReviewMedia.Where(m => m.ReviewId == reviewId).ToListAsync(ct);
            ctx.ReviewMedia.RemoveRange(media);
            ctx.ProductReviews.Remove(review);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, userId, "review.deleted", new { reviewId, review.ProductId }));
            return media.Select(m => m.FileKey).ToList();
        }, ct);
        await DeleteFilesAsync(keys, ct);
    }

    private async Task DeleteFilesAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        foreach (var key in keys)
        {
            try { await _files.DeleteAsync(key, ct); } catch { /* an orphan file is harmless; the review itself is already consistent */ }
        }
    }

    // ---------------------------------------------------------------- the store's staff

    public Task<PageResult<StaffReviewRow>> ListForStaffAsync(Guid tenantId, ReviewStatus? status, int? rating, bool? unreplied, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var q = ctx.ProductReviews.AsNoTracking().AsQueryable();
            if (status is not null) q = q.Where(r => r.Status == status);
            if (rating is >= 1 and <= 5) q = q.Where(r => r.Rating == rating);
            if (unreplied == true) q = q.Where(r => r.ReplyText == null);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).Skip((p - 1) * size).Take(size)
                .Select(r => new
                {
                    r.Id, r.Rating, r.Comment, r.CreatedAt, r.Status, r.ReplyText, r.RepliedAt,
                    ProductName = ctx.Products.Where(x => x.Id == r.ProductId).Select(x => x.Name).FirstOrDefault(),
                    ProductSlug = ctx.Products.Where(x => x.Id == r.ProductId).Select(x => x.Slug).FirstOrDefault(),
                    Customer = ctx.CustomerAccounts.Where(a => a.Id == r.CustomerAccountId).Select(a => a.FullName).FirstOrDefault(),
                    Variant = ctx.OrderItems.Where(i => i.Id == r.OrderItemId).Select(i => i.VariantName).FirstOrDefault(),
                }).ToListAsync(ct);
            var media = await MediaOfAsync(ctx, rows.Select(r => r.Id).ToList(), ct);
            var items = rows.Select(r => new StaffReviewRow(r.Id, r.ProductName ?? "", r.ProductSlug ?? "", r.Customer ?? "", r.Rating, r.Comment, r.Variant,
                r.CreatedAt, r.Status, media.GetValueOrDefault(r.Id) ?? new List<ReviewMediaDto>(), r.ReplyText, r.RepliedAt)).ToList();
            return new PageResult<StaffReviewRow>(items, p, size, total);
        }, ct);
    }

    /// <summary>The store answers a review in public. Empty text removes the answer.</summary>
    public Task ReplyAsync(Guid tenantId, Guid actor, Guid reviewId, string? text, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var r = await ctx.ProductReviews.FirstOrDefaultAsync(x => x.Id == reviewId, ct) ?? throw new AppException(404, "Review not found");
            var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            r.ReplyText = clean;
            r.RepliedAt = clean is null ? null : DateTime.UtcNow;
            r.RepliedBy = clean is null ? null : actor;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, clean is null ? "review.reply_removed" : "review.replied", new { reviewId }));
            return true;
        }, ct);

    public Task SetHiddenAsync(Guid tenantId, Guid actor, Guid reviewId, bool hidden, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var r = await ctx.ProductReviews.FirstOrDefaultAsync(x => x.Id == reviewId, ct) ?? throw new AppException(404, "Review not found");
            r.Status = hidden ? ReviewStatus.Hidden : ReviewStatus.Visible;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, hidden ? "review.hidden" : "review.shown", new { reviewId }));
            return true;
        }, ct);

    /// <summary>Back office preview of a review's file, also for hidden reviews.</summary>
    public async Task<(Stream Content, string ContentType)> OpenForStaffAsync(Guid tenantId, Guid mediaId, CancellationToken ct)
    {
        var m = await _db.InTenantAsync(tenantId, ctx => ctx.ReviewMedia.AsNoTracking().Where(x => x.Id == mediaId)
            .Select(x => new { x.FileKey, x.ContentType }).FirstOrDefaultAsync(ct), ct) ?? throw new AppException(404, "File not found");
        var s = await _files.OpenAsync(m.FileKey, ct) ?? throw new AppException(404, "File not found");
        return (s, m.ContentType);
    }
}
