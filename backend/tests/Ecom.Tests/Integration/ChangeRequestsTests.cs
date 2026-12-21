using System.Text.Json;
using Ecom.Api.Catalog;
using Ecom.Api.Changes;
using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Promotions;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>
/// Staff propose, the owner approves: the change must not happen before approval, must happen exactly once after it,
/// and must be refused for people who lack the rights. Needs the setup step to have run (table change_requests).
/// </summary>
public sealed class ChangeRequestsTests : IAsyncLifetime
{
    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly ChangesService _changes;
    private readonly CatalogService _catalog;
    private readonly InventoryService _inventory;

    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _staff = Guid.NewGuid();
    private readonly Guid _owner = Guid.NewGuid();
    private Guid _product, _variant;

    private static readonly HashSet<string> StaffPerms = new() { "product.read", "promotion.read", "change.request" };
    private static readonly HashSet<string> OwnerPerms = new() { "product.read", "product.write", "promotion.read", "promotion.manage", "change.request", "change.approve" };

    public ChangeRequestsTests()
    {
        _catalog = new CatalogService(_db);
        _inventory = new InventoryService(_db);
        _changes = new ChangesService(_db, _catalog, _inventory, new PromotionsService(_db));
    }

    public async Task InitializeAsync()
    {
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = $"c{_tenant:N}"[..20], Name = "Approvals test", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        (_product, _variant) = await _db.InTenantAsync(_tenant, ctx =>
        {
            var p = new Product { TenantId = _tenant, Name = "Watch", Slug = "watch", Status = ProductStatus.Active };
            var v = new Variant { TenantId = _tenant, Sku = "W-1", Name = "Black", PriceVnd = 890_000 };
            p.Variants.Add(v);
            ctx.Products.Add(p);
            return Task.FromResult((p.Id, v.Id));
        });
    }

    public async Task DisposeAsync()
    {
        // Audit rows are append-only for the app login and are left behind on purpose.
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.ChangeRequests.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StockMovements.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.InventoryLevels.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Variants.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Products.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Coupons.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Warehouses.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync();
            return true;
        });
    }

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    private Task<ChangeRow> SubmitPriceAsync(long price) => _changes.SubmitAsync(_tenant, _staff, StaffPerms, new SubmitChangeRequest
    {
        Kind = ChangeKinds.VariantUpdate, ParentId = _product, TargetId = _variant, Reason = "Competitor is cheaper",
        Payload = Json($$"""{"priceVnd": {{price}} }"""),
    }, CancellationToken.None);

    private Task<long> PriceAsync() => _db.InTenantAsync(_tenant, ctx => ctx.Variants.AsNoTracking().Where(v => v.Id == _variant).Select(v => v.PriceVnd).FirstAsync());

    [IntegrationFact]
    public async Task A_proposal_changes_nothing_until_the_owner_approves_and_then_applies_once()
    {
        var row = await SubmitPriceAsync(950_000);
        Assert.Equal(ChangeStatus.Pending, row.Status);
        Assert.Contains("Watch", row.Title);
        Assert.Equal(890_000, row.Snapshot!.Value.GetProperty("priceVnd").GetInt64());   // the approver sees the current price
        Assert.Equal(890_000, await PriceAsync());

        var done = await _changes.ApproveAsync(_tenant, _owner, OwnerPerms, row.Id, "ok", CancellationToken.None);
        Assert.Equal(ChangeStatus.Approved, done.Status);
        Assert.Equal(950_000, await PriceAsync());

        var again = await Assert.ThrowsAsync<AppException>(() => _changes.ApproveAsync(_tenant, _owner, OwnerPerms, row.Id, null, CancellationToken.None));
        Assert.Equal(409, again.Status);
    }

    [IntegrationFact]
    public async Task A_rejected_proposal_leaves_the_catalogue_alone()
    {
        var row = await SubmitPriceAsync(1_000);
        var rejected = await _changes.RejectAsync(_tenant, _owner, row.Id, "too low", CancellationToken.None);
        Assert.Equal(ChangeStatus.Rejected, rejected.Status);
        Assert.Equal("too low", rejected.DecisionNote);
        Assert.Equal(890_000, await PriceAsync());
    }

    [IntegrationFact]
    public async Task Nobody_approves_their_own_proposal_and_approval_needs_the_write_permission()
    {
        var row = await SubmitPriceAsync(900_000);
        var self = await Assert.ThrowsAsync<AppException>(() => _changes.ApproveAsync(_tenant, _staff, OwnerPerms, row.Id, null, CancellationToken.None));
        Assert.Equal(403, self.Status);

        var weak = new HashSet<string> { "change.approve", "product.read" };   // may decide, but could not edit products directly
        var noWrite = await Assert.ThrowsAsync<AppException>(() => _changes.ApproveAsync(_tenant, _owner, weak, row.Id, null, CancellationToken.None));
        Assert.Equal(403, noWrite.Status);
        Assert.Equal(890_000, await PriceAsync());
    }

    [IntegrationFact]
    public async Task Proposing_needs_the_right_to_view_the_thing_and_only_the_proposer_can_withdraw()
    {
        var blind = await Assert.ThrowsAsync<AppException>(() => _changes.SubmitAsync(_tenant, _staff, new HashSet<string> { "change.request" },
            new SubmitChangeRequest { Kind = ChangeKinds.StockAdjust, Payload = Json($$"""{"variantId":"{{_variant}}","delta":5}""") }, CancellationToken.None));
        Assert.Equal(403, blind.Status);

        var row = await SubmitPriceAsync(900_000);
        var stranger = await Assert.ThrowsAsync<AppException>(() => _changes.CancelAsync(_tenant, _owner, row.Id, CancellationToken.None));
        Assert.Equal(403, stranger.Status);
        var cancelled = await _changes.CancelAsync(_tenant, _staff, row.Id, CancellationToken.None);
        Assert.Equal(ChangeStatus.Cancelled, cancelled.Status);
        var late = await Assert.ThrowsAsync<AppException>(() => _changes.ApproveAsync(_tenant, _owner, OwnerPerms, row.Id, null, CancellationToken.None));
        Assert.Equal(409, late.Status);
    }

    [IntegrationFact]
    public async Task A_stock_request_adds_stock_only_after_approval()
    {
        var row = await _changes.SubmitAsync(_tenant, _staff, StaffPerms, new SubmitChangeRequest
        {
            Kind = ChangeKinds.StockAdjust, Reason = "New delivery from the supplier",
            Payload = Json($$"""{"variantId":"{{_variant}}","delta":20}"""),
        }, CancellationToken.None);
        Assert.Equal(0, row.Snapshot!.Value.GetProperty("onHand").GetInt32());
        Assert.Equal(_variant, row.TargetId);

        await _changes.ApproveAsync(_tenant, _owner, OwnerPerms, row.Id, null, CancellationToken.None);
        var stock = await _inventory.ListAsync(_tenant, null, null, 1, 20, CancellationToken.None);
        Assert.Equal(20, stock.Items.Single(s => s.VariantId == _variant).OnHand);
    }

    [IntegrationFact]
    public async Task A_coupon_proposal_creates_the_coupon_on_approval_and_a_duplicate_code_is_caught_early()
    {
        SubmitChangeRequest Coupon(string code) => new() { Kind = ChangeKinds.CouponCreate, Payload = Json($$"""{"code":"{{code}}","kind":"percent","value":10}""") };

        var row = await _changes.SubmitAsync(_tenant, _staff, StaffPerms, Coupon("spring10"), CancellationToken.None);
        Assert.Equal("SPRING10", row.Title);
        await _changes.ApproveAsync(_tenant, _owner, OwnerPerms, row.Id, null, CancellationToken.None);

        var dup = await Assert.ThrowsAsync<AppException>(() => _changes.SubmitAsync(_tenant, _staff, StaffPerms, Coupon("SPRING10"), CancellationToken.None));
        Assert.Equal(409, dup.Status);
    }

    [IntegrationFact]
    public async Task When_applying_fails_the_proposal_goes_back_to_waiting_and_the_error_is_shown()
    {
        var row = await _changes.SubmitAsync(_tenant, _staff, StaffPerms, new SubmitChangeRequest
        {
            Kind = ChangeKinds.VariantAdd, ParentId = _product,
            Payload = Json("""{"sku":"W-1","name":"Duplicate SKU","priceVnd":1000}"""),   // W-1 already exists
        }, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<AppException>(() => _changes.ApproveAsync(_tenant, _owner, OwnerPerms, row.Id, null, CancellationToken.None));
        Assert.Equal(409, ex.Status);

        var list = await _changes.ListAsync(_tenant, _owner, true, ChangeStatus.Pending, 1, 20, CancellationToken.None);
        Assert.Contains(list.Items, r => r.Id == row.Id);
    }

    [IntegrationFact]
    public async Task People_without_approval_rights_see_only_their_own_proposals()
    {
        var mine = await SubmitPriceAsync(900_000);
        var other = Guid.NewGuid();
        var theirs = await _changes.SubmitAsync(_tenant, other, StaffPerms, new SubmitChangeRequest
        {
            Kind = ChangeKinds.VariantUpdate, ParentId = _product, TargetId = _variant, Payload = Json("""{"isActive":false}"""),
        }, CancellationToken.None);

        var own = await _changes.ListAsync(_tenant, _staff, false, null, 1, 20, CancellationToken.None);
        Assert.Contains(own.Items, r => r.Id == mine.Id);
        Assert.DoesNotContain(own.Items, r => r.Id == theirs.Id);

        var all = await _changes.ListAsync(_tenant, _owner, true, null, 1, 20, CancellationToken.None);
        Assert.Equal(2, all.Total);
    }
}
