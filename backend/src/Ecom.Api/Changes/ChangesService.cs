using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Ecom.Api.Auth;
using Ecom.Api.Catalog;
using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Promotions;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Changes;

public sealed class SubmitChangeRequest
{
    [Required, MaxLength(30)] public string Kind { get; init; } = "";
    /// <summary>The product, variant or coupon the change is about. Not used for new products and new coupons.</summary>
    public Guid? TargetId { get; init; }
    /// <summary>The product that owns the variant, for variant changes.</summary>
    public Guid? ParentId { get; init; }
    [MaxLength(500)] public string? Reason { get; init; }
    /// <summary>The body the direct edit would take.</summary>
    public JsonElement Payload { get; init; }
}

public sealed class DecideChangeRequest
{
    [MaxLength(500)] public string? Note { get; init; }
}

public sealed record ChangeRow(
    Guid Id, string Kind, Guid? TargetId, Guid? ParentId, string Title, JsonElement Payload, JsonElement? Snapshot,
    string? Reason, ChangeStatus Status, string RequestedBy, DateTime RequestedAt, string? DecidedBy, DateTime? DecidedAt, string? DecisionNote);

/// <summary>
/// Staff propose, the owner decides. Approving applies the stored payload through the same service the direct edit uses, so the
/// rules (quota, unique SKU, stock never below reserved) are the same either way and the audit trail names the approver.
/// </summary>
public sealed class ChangesService
{
    private const int MaxPendingPerPerson = 50;

    private readonly ITenantDb _db;
    private readonly CatalogService _catalog;
    private readonly InventoryService _inventory;
    private readonly PromotionsService _promotions;

    public ChangesService(ITenantDb db, CatalogService catalog, InventoryService inventory, PromotionsService promotions)
    {
        _db = db;
        _catalog = catalog;
        _inventory = inventory;
        _promotions = promotions;
    }

    public async Task<PageResult<ChangeRow>> ListAsync(Guid tenantId, Guid userId, bool all, ChangeStatus? status, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize, 50);
        return await _db.InTenantAsync(tenantId, async ctx =>
        {
            IQueryable<ChangeRequest> query = ctx.ChangeRequests.AsNoTracking();
            if (!all) query = query.Where(x => x.RequestedBy == userId);   // people without approval rights see only their own
            if (status is { } s) query = query.Where(x => x.Status == s);
            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(x => x.RequestedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
            return new PageResult<ChangeRow>(await ToRowsAsync(ctx, rows, ct), p, size, total);
        }, ct);
    }

    public async Task<ChangeRow> SubmitAsync(Guid tenantId, Guid actor, IReadOnlySet<string> actorPerms, SubmitChangeRequest dto, CancellationToken ct)
    {
        if (!ChangeKinds.IsKnown(dto.Kind)) throw new AppException(400, "Unknown kind of change");
        if (!actorPerms.Contains(ChangeKinds.ReadPermission(dto.Kind)))
            throw new AppException(403, "You cannot propose changes to something you are not allowed to view");

        var payload = ChangePayloads.Parse(dto.Kind, dto.Payload);

        return await _db.InTenantAsync(tenantId, async ctx =>
        {
            var waiting = await ctx.ChangeRequests.CountAsync(x => x.RequestedBy == actor && x.Status == ChangeStatus.Pending, ct);
            if (waiting >= MaxPendingPerPerson)
                throw new AppException(409, "You already have many proposals waiting. Wait for a decision or cancel some first.");

            var d = await DescribeAsync(ctx, dto, payload, ct);
            var request = new ChangeRequest
            {
                TenantId = tenantId, Kind = dto.Kind, TargetId = d.TargetId, ParentId = d.ParentId, Title = Clip(d.Title, 300),
                Payload = ChangePayloads.Write(payload),
                Snapshot = d.Snapshot is { Count: > 0 } ? JsonSerializer.Serialize(d.Snapshot, ChangePayloads.Options) : null,
                Reason = string.IsNullOrWhiteSpace(dto.Reason) ? null : dto.Reason.Trim(),
                RequestedBy = actor,
            };
            ctx.ChangeRequests.Add(request);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "change.requested", new { id = request.Id, kind = request.Kind, title = request.Title }));
            return (await ToRowsAsync(ctx, new List<ChangeRequest> { request }, ct))[0];
        }, ct);
    }

    public async Task<ChangeRow> ApproveAsync(Guid tenantId, Guid actor, IReadOnlySet<string> actorPerms, Guid id, string? note, CancellationToken ct)
    {
        var req = await LoadAsync(tenantId, id, ct);
        if (req.Status != ChangeStatus.Pending) throw new AppException(409, "This proposal was already decided");
        if (!ChangeRules.CanDecide(req.RequestedBy, actor)) throw new AppException(403, "You cannot decide on a proposal you made yourself");
        if (!actorPerms.Contains(ChangeKinds.WritePermission(req.Kind)))
            throw new AppException(403, "You cannot approve a change you could not make yourself");

        // Claim first: of two people clicking Approve together, only one gets here, so the change is applied once.
        await ClaimAsync(tenantId, id, ChangeStatus.Approved, actor, note, ct);
        try
        {
            await ApplyAsync(tenantId, actor, req, ct);
        }
        catch
        {
            // The change did not go through (for example the SKU is taken now): put the proposal back so it can be rejected or retried.
            try { await ReleaseAsync(tenantId, id); } catch { /* best effort: the original error is the one to report */ }
            throw;
        }

        await _db.InTenantAsync(tenantId, ctx =>
        {
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "change.approved", new { id, kind = req.Kind, title = req.Title, requestedBy = req.RequestedBy }));
            return Task.FromResult(true);
        }, ct);
        return await RowAsync(tenantId, id, ct);
    }

    public async Task<ChangeRow> RejectAsync(Guid tenantId, Guid actor, Guid id, string? note, CancellationToken ct)
    {
        var req = await LoadAsync(tenantId, id, ct);
        if (req.Status != ChangeStatus.Pending) throw new AppException(409, "This proposal was already decided");
        if (!ChangeRules.CanDecide(req.RequestedBy, actor)) throw new AppException(403, "You cannot decide on a proposal you made yourself");
        await ClaimAsync(tenantId, id, ChangeStatus.Rejected, actor, note, ct);
        await _db.InTenantAsync(tenantId, ctx =>
        {
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "change.rejected", new { id, kind = req.Kind, title = req.Title, requestedBy = req.RequestedBy }));
            return Task.FromResult(true);
        }, ct);
        return await RowAsync(tenantId, id, ct);
    }

    /// <summary>The person who made a proposal can withdraw it while it is still waiting.</summary>
    public async Task<ChangeRow> CancelAsync(Guid tenantId, Guid actor, Guid id, CancellationToken ct)
    {
        var req = await LoadAsync(tenantId, id, ct);
        if (req.RequestedBy != actor) throw new AppException(403, "Only the person who made the proposal can withdraw it");
        if (req.Status != ChangeStatus.Pending) throw new AppException(409, "This proposal was already decided");
        await ClaimAsync(tenantId, id, ChangeStatus.Cancelled, actor, null, ct);
        await _db.InTenantAsync(tenantId, ctx =>
        {
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "change.cancelled", new { id, kind = req.Kind, title = req.Title }));
            return Task.FromResult(true);
        }, ct);
        return await RowAsync(tenantId, id, ct);
    }

    // ---------------- helpers ----------------

    private async Task<ChangeRequest> LoadAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        await _db.InTenantAsync(tenantId, ctx => ctx.ChangeRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct), ct)
        ?? throw new AppException(404, "Proposal not found");

    private async Task ClaimAsync(Guid tenantId, Guid id, ChangeStatus to, Guid actor, string? note, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var claimed = await _db.InTenantAsync(tenantId, ctx => ctx.ChangeRequests.Where(x => x.Id == id && x.Status == ChangeStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, to).SetProperty(x => x.DecidedBy, (Guid?)actor)
                .SetProperty(x => x.DecidedAt, (DateTime?)now).SetProperty(x => x.DecisionNote, cleanNote), ct), ct);
        if (claimed == 0) throw new AppException(409, "This proposal was already decided");
    }

    private Task ReleaseAsync(Guid tenantId, Guid id) =>
        _db.InTenantAsync(tenantId, ctx => ctx.ChangeRequests.Where(x => x.Id == id && x.Status == ChangeStatus.Approved)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, ChangeStatus.Pending).SetProperty(x => x.DecidedBy, (Guid?)null)
                .SetProperty(x => x.DecidedAt, (DateTime?)null).SetProperty(x => x.DecisionNote, (string?)null)), CancellationToken.None);

    private async Task<ChangeRow> RowAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        await _db.InTenantAsync(tenantId, async ctx =>
        {
            var entity = await ctx.ChangeRequests.AsNoTracking().FirstAsync(x => x.Id == id, ct);
            return (await ToRowsAsync(ctx, new List<ChangeRequest> { entity }, ct))[0];
        }, ct);

    private Task ApplyAsync(Guid tenantId, Guid actor, ChangeRequest r, CancellationToken ct)
    {
        var value = ChangePayloads.Read(r.Kind, r.Payload);
        return r.Kind switch
        {
            ChangeKinds.ProductCreate => _catalog.CreateProductAsync(tenantId, actor, (CreateProductRequest)value, ct),
            ChangeKinds.ProductUpdate => _catalog.UpdateProductAsync(tenantId, actor, Need(r.TargetId), (UpdateProductRequest)value, ct),
            ChangeKinds.VariantAdd => _catalog.AddVariantAsync(tenantId, actor, Need(r.ParentId), (VariantInput)value, ct),
            ChangeKinds.VariantUpdate => _catalog.UpdateVariantAsync(tenantId, actor, Need(r.ParentId), Need(r.TargetId), (UpdateVariantRequest)value, ct),
            ChangeKinds.StockAdjust => _inventory.AdjustAsync(tenantId, actor, (AdjustStockRequest)value, ct),
            ChangeKinds.CouponCreate => _promotions.CreateAsync(tenantId, actor, (CouponRequest)value, ct),
            ChangeKinds.CouponActivate => _promotions.SetActiveAsync(tenantId, actor, Need(r.TargetId), true, ct),
            ChangeKinds.CouponDeactivate => _promotions.SetActiveAsync(tenantId, actor, Need(r.TargetId), false, ct),
            _ => throw new AppException(400, "Unknown kind of change"),
        };
    }

    private static Guid Need(Guid? id) => id ?? throw new AppException(400, "This proposal has no target");

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed record Described(string Title, Guid? TargetId, Guid? ParentId, Dictionary<string, object?>? Snapshot);

    /// <summary>Checks the target exists and records its current values, so the approver sees "from → to" without opening other pages.</summary>
    private static async Task<Described> DescribeAsync(EcomDbContext ctx, SubmitChangeRequest dto, object payload, CancellationToken ct)
    {
        switch (dto.Kind)
        {
            case ChangeKinds.ProductCreate:
            {
                var p = (CreateProductRequest)payload;
                var snap = new Dictionary<string, object?>();
                if (p.CategoryId is { } cid) snap["newCategoryName"] = await CategoryNameAsync(ctx, cid, ct) ?? throw new AppException(400, "Category not found");
                return new Described(p.Name.Trim(), null, null, snap);
            }
            case ChangeKinds.ProductUpdate:
            {
                var id = dto.TargetId ?? throw new AppException(400, "Choose the product to change");
                var u = (UpdateProductRequest)payload;
                var cur = await ctx.Products.AsNoTracking().Where(x => x.Id == id)
                    .Select(x => new { x.Name, x.Description, x.CategoryId, x.Status }).FirstOrDefaultAsync(ct)
                    ?? throw new AppException(404, "Product not found");
                var snap = new Dictionary<string, object?>();
                if (u.Name is not null) snap["name"] = cur.Name;
                if (u.Description is not null) snap["description"] = cur.Description;
                if (u.Status is not null) snap["status"] = cur.Status;
                if (u.CategoryId is { } next)
                {
                    snap["categoryName"] = cur.CategoryId is { } was ? await CategoryNameAsync(ctx, was, ct) : null;
                    snap["newCategoryName"] = await CategoryNameAsync(ctx, next, ct) ?? throw new AppException(400, "Category not found");
                }
                return new Described(cur.Name, id, null, snap);
            }
            case ChangeKinds.VariantAdd:
            {
                var productId = dto.ParentId ?? throw new AppException(400, "Choose the product to add the variant to");
                var name = await ctx.Products.AsNoTracking().Where(x => x.Id == productId).Select(x => x.Name).FirstOrDefaultAsync(ct)
                           ?? throw new AppException(404, "Product not found");
                return new Described(name, null, productId, null);
            }
            case ChangeKinds.VariantUpdate:
            {
                var productId = dto.ParentId ?? throw new AppException(400, "Choose the product");
                var variantId = dto.TargetId ?? throw new AppException(400, "Choose the variant to change");
                var u = (UpdateVariantRequest)payload;
                var cur = await ctx.Variants.AsNoTracking().Where(x => x.Id == variantId && x.ProductId == productId)
                    .Select(x => new { x.Sku, x.Name, ProductName = x.Product!.Name, x.PriceVnd, x.CompareAtPriceVnd, x.WeightGrams, x.IsActive })
                    .FirstOrDefaultAsync(ct) ?? throw new AppException(404, "Variant not found");
                var snap = new Dictionary<string, object?> { ["sku"] = cur.Sku };
                if (u.Name is not null) snap["name"] = cur.Name;
                if (u.PriceVnd is not null) snap["priceVnd"] = cur.PriceVnd;
                if (u.CompareAtPriceVnd is not null) snap["compareAtPriceVnd"] = cur.CompareAtPriceVnd;
                if (u.WeightGrams is not null) snap["weightGrams"] = cur.WeightGrams;
                if (u.IsActive is not null) snap["isActive"] = cur.IsActive;
                return new Described($"{cur.ProductName} ({cur.Name})", variantId, productId, snap);
            }
            case ChangeKinds.StockAdjust:
            {
                var s = (AdjustStockRequest)payload;
                var v = await ctx.Variants.AsNoTracking().Where(x => x.Id == s.VariantId)
                    .Select(x => new { x.Sku, x.Name, ProductName = x.Product!.Name }).FirstOrDefaultAsync(ct)
                    ?? throw new AppException(404, "Variant not found");
                var warehouseId = s.WarehouseId ?? await InventoryOps.DefaultWarehouseIdAsync(ctx, ct);
                var level = await ctx.InventoryLevels.AsNoTracking().Where(l => l.VariantId == s.VariantId && l.WarehouseId == warehouseId)
                    .Select(l => new { l.OnHand, l.Reserved }).FirstOrDefaultAsync(ct);
                var onHand = level?.OnHand ?? 0;
                var reserved = level?.Reserved ?? 0;
                var snap = new Dictionary<string, object?> { ["sku"] = v.Sku, ["onHand"] = onHand, ["reserved"] = reserved, ["available"] = onHand - reserved };
                return new Described($"{v.ProductName} ({v.Name})", s.VariantId, null, snap);
            }
            case ChangeKinds.CouponCreate:
            {
                var c = (CouponRequest)payload;
                var code = c.Code.Trim().ToUpperInvariant();
                if (await ctx.Coupons.AnyAsync(x => x.Code == code, ct)) throw new AppException(409, "Coupon code already exists");
                return new Described(code, null, null, null);
            }
            default: // coupon.activate / coupon.deactivate
            {
                var id = dto.TargetId ?? throw new AppException(400, "Choose the coupon");
                var cur = await ctx.Coupons.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Code, x.IsActive }).FirstOrDefaultAsync(ct)
                          ?? throw new AppException(404, "Coupon not found");
                var wantActive = dto.Kind == ChangeKinds.CouponActivate;
                if (cur.IsActive == wantActive) throw new AppException(409, wantActive ? "The coupon is already active" : "The coupon is already switched off");
                return new Described(cur.Code, id, null, new Dictionary<string, object?> { ["isActive"] = cur.IsActive });
            }
        }
    }

    private static Task<string?> CategoryNameAsync(EcomDbContext ctx, Guid id, CancellationToken ct) =>
        ctx.Categories.AsNoTracking().Where(c => c.Id == id).Select(c => (string?)c.Name).FirstOrDefaultAsync(ct);

    private static async Task<List<ChangeRow>> ToRowsAsync(EcomDbContext ctx, List<ChangeRequest> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.RequestedBy).Concat(rows.Where(r => r.DecidedBy is not null).Select(r => r.DecidedBy!.Value)).Distinct().ToList();
        var emails = ids.Count == 0
            ? new Dictionary<Guid, string>()
            : (await ctx.Memberships.AsNoTracking().Where(m => ids.Contains(m.UserId)).Select(m => new { m.UserId, m.User.Email }).ToListAsync(ct))
                .GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.First().Email);
        string Who(Guid? id) => id is { } g && emails.TryGetValue(g, out var e) ? e : "";

        return rows.Select(r => new ChangeRow(
            r.Id, r.Kind, r.TargetId, r.ParentId, r.Title,
            JsonSerializer.Deserialize<JsonElement>(r.Payload),
            r.Snapshot is null ? null : JsonSerializer.Deserialize<JsonElement>(r.Snapshot),
            r.Reason, r.Status, Who(r.RequestedBy), r.RequestedAt,
            r.DecidedBy is null ? null : Who(r.DecidedBy), r.DecidedAt, r.DecisionNote)).ToList();
    }
}

[ApiController]
[Route("api/changes")]
public sealed class ChangesController : ControllerBase
{
    private readonly ChangesService _svc;
    private readonly IPermissionService _perms;

    public ChangesController(ChangesService svc, IPermissionService perms)
    {
        _svc = svc;
        _perms = perms;
    }

    /// <summary>Approvers see every proposal of the store; everyone else sees their own.</summary>
    [HttpGet, RequireAnyPermissions("change.request", "change.approve")]
    public async Task<IActionResult> List([FromQuery] ChangeStatus? status, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var tenantId = User.RequireTenantId();
        var granted = await _perms.ForMemberAsync(User.UserId(), tenantId, ct);
        return Ok(await _svc.ListAsync(tenantId, User.UserId(), granted.Contains("change.approve"), status, page, pageSize, ct));
    }

    [HttpPost, RequirePermissions("change.request")]
    public async Task<IActionResult> Submit(SubmitChangeRequest dto, CancellationToken ct)
    {
        var tenantId = User.RequireTenantId();
        var granted = await _perms.ForMemberAsync(User.UserId(), tenantId, ct);
        return Ok(await _svc.SubmitAsync(tenantId, User.UserId(), granted, dto, ct));
    }

    [HttpPost("{id:guid}/approve"), RequirePermissions("change.approve")]
    public async Task<IActionResult> Approve(Guid id, DecideChangeRequest dto, CancellationToken ct)
    {
        var tenantId = User.RequireTenantId();
        var granted = await _perms.ForMemberAsync(User.UserId(), tenantId, ct);
        return Ok(await _svc.ApproveAsync(tenantId, User.UserId(), granted, id, dto.Note, ct));
    }

    [HttpPost("{id:guid}/reject"), RequirePermissions("change.approve")]
    public async Task<IActionResult> Reject(Guid id, DecideChangeRequest dto, CancellationToken ct) =>
        Ok(await _svc.RejectAsync(User.RequireTenantId(), User.UserId(), id, dto.Note, ct));

    [HttpPost("{id:guid}/cancel"), RequirePermissions("change.request")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) =>
        Ok(await _svc.CancelAsync(User.RequireTenantId(), User.UserId(), id, ct));
}
