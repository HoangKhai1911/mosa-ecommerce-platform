using System.Text.Json;
using Ecom.Api.Changes;
using Ecom.Api.Catalog;
using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Promotions;
using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public class ChangePermissionCatalogTests
{
    [Fact]
    public void The_new_permissions_are_in_the_tenant_catalog()
    {
        foreach (var code in new[] { "change.request", "change.approve", "promotion.read" })
            Assert.Contains(code, Permissions.Tenant);
    }

    [Fact]
    public void Every_kind_names_a_read_and_a_write_permission_from_the_catalog()
    {
        foreach (var kind in ChangeKinds.All)
        {
            Assert.Contains(ChangeKinds.ReadPermission(kind), Permissions.Tenant);
            Assert.Contains(ChangeKinds.WritePermission(kind), Permissions.Tenant);
        }
    }

    [Fact]
    public void Coupon_changes_need_the_coupon_permissions_and_everything_else_the_product_ones()
    {
        Assert.Equal("promotion.read", ChangeKinds.ReadPermission(ChangeKinds.CouponCreate));
        Assert.Equal(Permissions.PromotionManage, ChangeKinds.WritePermission(ChangeKinds.CouponDeactivate));
        Assert.Equal("product.read", ChangeKinds.ReadPermission(ChangeKinds.StockAdjust));
        Assert.Equal("product.write", ChangeKinds.WritePermission(ChangeKinds.VariantUpdate));
    }

    [Fact]
    public void Only_listed_kinds_are_known()
    {
        Assert.True(ChangeKinds.IsKnown("stock.adjust"));
        Assert.False(ChangeKinds.IsKnown("order.cancel"));
        Assert.False(ChangeKinds.IsKnown(null));
        Assert.All(ChangeKinds.All, k => Assert.NotNull(ChangePayloads.TypeFor(k)));
    }

    [Fact]
    public void Nobody_decides_on_their_own_proposal()
    {
        var me = Guid.NewGuid();
        Assert.False(ChangeRules.CanDecide(me, me));
        Assert.True(ChangeRules.CanDecide(me, Guid.NewGuid()));
    }
}

public class RoleTemplateTests
{
    private static readonly string[] OwnerOnly =
    {
        "product.write", "promotion.manage", "loyalty.manage", "loyalty.adjust", "staff.manage", "role.manage", "company.write",
        "ai.configure", "change.approve", "refund.approve", "refund.execute", "data.import", "data.export",
        "warehouse.manage", "branch.manage", "payment.config", "settlement.read",
    };

    [Fact]
    public void Templates_have_unique_names_that_fit_the_role_name_column()
    {
        Assert.Equal(RoleTemplates.All.Count, RoleTemplates.All.Select(t => t.Name).Distinct().Count());
        Assert.All(RoleTemplates.All, t => Assert.InRange(t.Name.Length, 1, 60));
        Assert.Equal(3, RoleTemplates.All.Count);
    }

    [Fact]
    public void Templates_only_use_permissions_from_the_catalog_without_repeats()
    {
        foreach (var t in RoleTemplates.All)
        {
            Assert.Empty(RoleRules.UnknownPermissions(t.Permissions));
            Assert.Equal(t.Permissions.Count, t.Permissions.Distinct().Count());
        }
    }

    [Fact]
    public void No_template_can_edit_the_catalogue_or_decide_for_the_owner()
    {
        foreach (var t in RoleTemplates.All)
            Assert.Empty(t.Permissions.Intersect(OwnerOnly));
    }

    [Fact]
    public void Staff_who_can_propose_can_also_see_what_they_propose_changes_to()
    {
        foreach (var t in RoleTemplates.All.Where(t => t.Permissions.Contains("change.request")))
        {
            Assert.Contains("product.read", t.Permissions);
            Assert.Contains("promotion.read", t.Permissions);
        }
    }

    [Fact]
    public void Customer_support_answers_customers_and_the_others_run_orders()
    {
        var byName = RoleTemplates.All.ToDictionary(t => t.Name, t => t.Permissions);
        Assert.Contains("chat.reply", byName[RoleTemplates.CustomerSupport]);
        Assert.DoesNotContain("order.update", byName[RoleTemplates.CustomerSupport]);
        Assert.Contains("order.update", byName[RoleTemplates.SalesAndWarehouse]);
        Assert.Contains("report.read", byName[RoleTemplates.StoreManager]);
        Assert.Contains("chat.reply", byName[RoleTemplates.StoreManager]);
    }
}

public class ChangePayloadTests
{
    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    [Fact]
    public void A_price_change_is_read_into_the_same_request_the_direct_edit_takes()
    {
        var v = Assert.IsType<UpdateVariantRequest>(ChangePayloads.Parse(ChangeKinds.VariantUpdate, Json("""{"priceVnd": 950000}""")));
        Assert.Equal(950_000, v.PriceVnd);
        Assert.Null(v.IsActive);
    }

    [Fact]
    public void Unknown_fields_are_refused_like_everywhere_else_in_the_api()
    {
        var ex = Assert.Throws<AppException>(() => ChangePayloads.Parse(ChangeKinds.VariantUpdate, Json("""{"priceVnd": 1000, "secret": 1}""")));
        Assert.Equal(400, ex.Status);
    }

    [Fact]
    public void Values_outside_the_allowed_range_are_refused_when_proposed_not_only_when_approved()
    {
        var ex = Assert.Throws<AppException>(() => ChangePayloads.Parse(ChangeKinds.VariantUpdate, Json("""{"priceVnd": -5}""")));
        Assert.Equal(400, ex.Status);
    }

    [Fact]
    public void A_compare_at_price_that_is_not_higher_than_the_price_is_refused()
    {
        var ex = Assert.Throws<AppException>(() =>
            ChangePayloads.Parse(ChangeKinds.VariantUpdate, Json("""{"priceVnd": 100000, "compareAtPriceVnd": 90000}""")));
        Assert.Contains("compare-at", ex.Message);
    }

    [Fact]
    public void A_new_product_is_checked_down_to_its_variants()
    {
        var bad = """{"name":"Shirt","status":"draft","variants":[{"sku":"bad sku!","name":"M","priceVnd":1000}]}""";
        Assert.Throws<AppException>(() => ChangePayloads.Parse(ChangeKinds.ProductCreate, Json(bad)));

        var good = """{"name":"Shirt","status":"draft","variants":[{"sku":"SH-1","name":"M","priceVnd":1000}]}""";
        var p = Assert.IsType<CreateProductRequest>(ChangePayloads.Parse(ChangeKinds.ProductCreate, Json(good)));
        Assert.Single(p.Variants);
        Assert.Equal(ProductStatus.Draft, p.Status);
    }

    [Fact]
    public void A_stock_change_needs_a_variant_and_a_non_zero_amount()
    {
        Assert.Throws<AppException>(() => ChangePayloads.Parse(ChangeKinds.StockAdjust, Json("""{"variantId":"00000000-0000-0000-0000-000000000000","delta":5}""")));
        var id = Guid.NewGuid();
        Assert.Throws<AppException>(() => ChangePayloads.Parse(ChangeKinds.StockAdjust, Json($$"""{"variantId":"{{id}}","delta":0}""")));
        var ok = Assert.IsType<AdjustStockRequest>(ChangePayloads.Parse(ChangeKinds.StockAdjust, Json($$"""{"variantId":"{{id}}","delta":-3,"note":"damaged"}""")));
        Assert.Equal(-3, ok.Delta);
        Assert.Equal("damaged", ok.Note);
    }

    [Fact]
    public void A_percent_coupon_over_one_hundred_is_refused()
    {
        var ex = Assert.Throws<AppException>(() =>
            ChangePayloads.Parse(ChangeKinds.CouponCreate, Json("""{"code":"BIG","kind":"percent","value":150}""")));
        Assert.Equal(400, ex.Status);
        Assert.IsType<CouponRequest>(ChangePayloads.Parse(ChangeKinds.CouponCreate, Json("""{"code":"SALE10","kind":"percent","value":10}""")));
    }

    [Fact]
    public void A_coupon_switch_takes_no_values_and_nothing_else()
    {
        Assert.IsType<EmptyPayload>(ChangePayloads.Parse(ChangeKinds.CouponActivate, Json("{}")));
        Assert.IsType<EmptyPayload>(ChangePayloads.Parse(ChangeKinds.CouponDeactivate, default));
        Assert.Throws<AppException>(() => ChangePayloads.Parse(ChangeKinds.CouponActivate, Json("""{"value":1}""")));
    }

    [Fact]
    public void A_missing_payload_and_an_unknown_kind_are_refused()
    {
        Assert.Throws<AppException>(() => ChangePayloads.Parse(ChangeKinds.ProductUpdate, default));
        Assert.Throws<AppException>(() => ChangePayloads.Parse("order.cancel", Json("{}")));
    }

    [Fact]
    public void What_is_stored_reads_back_to_the_same_request_and_leaves_out_unset_fields()
    {
        var parsed = ChangePayloads.Parse(ChangeKinds.ProductUpdate, Json("""{"status":"archived"}"""));
        var stored = ChangePayloads.Write(parsed);
        Assert.Equal("""{"status":"archived"}""", stored);

        var back = Assert.IsType<UpdateProductRequest>(ChangePayloads.Read(ChangeKinds.ProductUpdate, stored));
        Assert.Equal(ProductStatus.Archived, back.Status);
        Assert.Null(back.Name);
    }
}
