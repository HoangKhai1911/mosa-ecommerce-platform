using Ecom.Api.Ai;
using Ecom.Api.Delivery;
using Ecom.Api.Orders;
using Ecom.Domain;
using Microsoft.Extensions.Options;
using System.Text.Json.Nodes;
using Xunit;

namespace Ecom.Tests.Unit;

public class DraftOrderTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid ChatId = Guid.NewGuid();
    private static readonly Guid ShopperId = Guid.NewGuid();

    [Fact]
    public void A_draft_belongs_to_one_customer_and_expires()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var store = new DraftOrderStore(() => now);
        var draft = store.GetOrCreate(StoreId, ChatId, ShopperId);
        draft.SetLines(new[] { new DraftLine(Guid.NewGuid(), 2) }, now);

        Assert.Same(draft, store.Get(StoreId, ChatId, ShopperId));
        Assert.Null(store.Get(StoreId, ChatId, Guid.NewGuid()));          // somebody else with the same conversation id sees nothing
        Assert.Null(store.Get(Guid.NewGuid(), ChatId, ShopperId));            // and so does another store

        now = now.AddMinutes(31);
        Assert.Null(store.Get(StoreId, ChatId, ShopperId));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Every_change_makes_the_previous_summary_outdated()
    {
        var now = DateTime.UtcNow;
        var d = new DraftOrder(StoreId, ChatId, ShopperId, now);
        var variant = Guid.NewGuid();
        d.SetLines(new[] { new DraftLine(variant, 1) }, now);
        d.SetShipping(new DraftShipping("A", "0901234567", "1 Le Loi, Quan 1", null), now);
        var shown = d.Take();
        d.MarkShown(shown.Version, 3, now);

        var s = d.Take();
        Assert.Equal(s.Version, s.ShownVersion);
        Assert.Equal(3, s.ShownTurn);

        d.SetLines(new[] { new DraftLine(variant, 2) }, now);          // the customer changed the quantity afterwards
        s = d.Take();
        Assert.NotEqual(s.Version, s.ShownVersion);
    }

    [Fact]
    public void Zero_quantity_lines_are_dropped_and_only_one_caller_can_place()
    {
        var d = new DraftOrder(StoreId, ChatId, ShopperId, DateTime.UtcNow);
        d.SetLines(new[] { new DraftLine(Guid.NewGuid(), 0), new DraftLine(Guid.NewGuid(), 1) }, DateTime.UtcNow);
        Assert.Single(d.Take().Lines);

        Assert.True(d.TryBeginPlacing());
        Assert.False(d.TryBeginPlacing());
        d.EndPlacing();
        Assert.True(d.TryBeginPlacing());
    }

    [Fact]
    public void A_full_store_makes_room_instead_of_refusing_customers()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var store = new DraftOrderStore(() => now);
        for (var i = 0; i < 5000; i++) store.GetOrCreate(StoreId, Guid.NewGuid(), ShopperId);
        now = now.AddMinutes(40);                                       // all of them are stale now
        store.GetOrCreate(StoreId, Guid.NewGuid(), ShopperId);
        Assert.True(store.Count < 5000);
    }

    [Fact]
    public void Amounts_and_dates_are_written_the_Vietnamese_way()
    {
        Assert.Equal("1.250.000đ", DraftSummary.Vnd(1_250_000));
        Assert.Equal("0đ", DraftSummary.Vnd(0));
        Assert.Equal("02/12/2026", DraftSummary.Date(new DateOnly(2026, 12, 2)));
    }

    private static DraftView View(bool shipping = true, string[]? missing = null, string[]? problems = null, long tier = 0, long fee = 30_000) =>
        new(new[] { new DraftItemView("Áo thun", "Đen / M", 2, 150_000, 300_000) }, 300_000, tier, "Bạc", fee, 300_000 - tier + fee,
            shipping ? new DraftShipping("Nguyễn An", "0901234567", "12 Lê Lợi, Quận 1, TP.HCM", "Gọi trước khi giao") : null,
            "Dự kiến giao: 02/12/2026 - 03/12/2026 (khu vực TP.HCM)", missing ?? Array.Empty<string>(), problems ?? Array.Empty<string>());

    [Fact]
    public void A_ready_summary_lists_everything_and_asks_for_confirmation()
    {
        var text = DraftSummary.Render(View(tier: 15_000));
        Assert.DoesNotContain("\r", text);                                  // "\n" line ends on every platform
        Assert.Contains("thanh toán khi nhận hàng", text);
        Assert.Contains("- Áo thun (Đen / M) x2: 300.000đ", text);
        Assert.Contains("Ưu đãi Bạc: -15.000đ", text);
        Assert.Contains("Phí giao hàng: 30.000đ", text);
        Assert.Contains("Tổng cộng: 315.000đ", text);
        Assert.Contains("Giao tới: Nguyễn An, 0901234567, 12 Lê Lợi, Quận 1, TP.HCM", text);
        Assert.Contains("Ghi chú: Gọi trước khi giao", text);
        Assert.Contains("Dự kiến giao: 02/12/2026", text);
        Assert.EndsWith("Bạn trả lời \"xác nhận\" để mình đặt đơn này nhé.", text);
    }

    [Fact]
    public void An_incomplete_or_problematic_summary_never_asks_for_confirmation()
    {
        var missing = DraftSummary.Render(View(shipping: false, missing: new[] { "thông tin giao hàng (tên người nhận, số điện thoại, địa chỉ)" }));
        Assert.Contains("Còn thiếu: thông tin giao hàng", missing);
        Assert.DoesNotContain("xác nhận", missing);

        var problem = DraftSummary.Render(View(problems: new[] { "Áo thun (Đen / M) chỉ còn 1" }));
        Assert.Contains("Cần xử lý: Áo thun (Đen / M) chỉ còn 1.", problem);
        Assert.DoesNotContain("xác nhận", problem);
        Assert.False(View(problems: new[] { "x" }).Ready);
        Assert.True(View().Ready);
    }

    [Fact]
    public void Free_shipping_and_an_empty_draft_read_naturally()
    {
        Assert.Contains("Phí giao hàng: miễn phí", DraftSummary.Render(View(fee: 0)));
        var empty = DraftSummary.Render(new DraftView(Array.Empty<DraftItemView>(), 0, 0, null, 0, 0, null, null, new[] { "sản phẩm" }, Array.Empty<string>()));
        Assert.Contains("chưa có sản phẩm", empty);
        Assert.DoesNotContain("Tổng cộng", empty);
    }

    [Fact]
    public void Delivery_lines_need_a_configured_and_served_address()
    {
        var none = new DeliveryEstimate(false, false, null, null, null, null, null, false, null, null);
        var unserved = new DeliveryEstimate(true, false, null, null, null, null, null, false, 17, null);
        Assert.Null(DraftSummary.DeliveryLine(none));
        Assert.Null(DraftSummary.DeliveryLine(unserved));

        var range = new DeliveryEstimate(true, true, "Nội thành", 1, 2, new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 3), true, 17, "Giao 8h-20h");
        var text = DraftSummary.DeliveryLine(range)!;
        Assert.Contains("02/12/2026 - 03/12/2026", text);
        Assert.Contains("khu vực Nội thành", text);
        Assert.Contains("Đơn đặt từ 17h được xử lý từ ngày hôm sau", text);
        Assert.Contains("Giao 8h-20h", text);

        var sameDay = range with { Latest = range.Earliest, AfterCutoff = false, Window = null };
        Assert.Equal("Dự kiến giao: 02/12/2026 (khu vực Nội thành)", DraftSummary.DeliveryLine(sameDay));
    }

    [Fact]
    public void The_placed_order_text_carries_the_real_number_and_total()
    {
        var order = new OrderDto(Guid.NewGuid(), "OD261201-ABCD23", OrderStatus.Pending, PaymentMethod.Cod, 300_000, 0, 30_000, 330_000, null,
            "Nguyễn An", "0901234567", "12 Lê Lợi, Quận 1", null, null, DateTime.UtcNow,
            new[] { new OrderItemDto(Guid.NewGuid(), "SKU", "Áo thun", "Đen / M", 150_000, 2, 300_000) });
        var text = DraftSummary.RenderPlaced(order, "Dự kiến giao: 02/12/2026");
        Assert.Contains("Mã đơn: OD261201-ABCD23", text);
        Assert.Contains("Tổng thanh toán khi nhận hàng: 330.000đ", text);
        Assert.Contains("Dự kiến giao: 02/12/2026", text);
    }

    // The tool list is what decides what the model can even attempt, so it is worth pinning down.
    private static AssistantTools Tools() =>
        new(null!, null!, null!, null!, null!, null!, new DraftOrderStore(), Options.Create(new AiOptions()), null!);

    [Fact]
    public void Guests_are_offered_only_the_delivery_estimate_among_the_new_tools()
    {
        var names = Tools().Definitions(signedIn: false).Select(t => t.Name).ToList();
        Assert.Contains("estimate_delivery", names);
        foreach (var n in new[] { "draft_order_add_item", "draft_order_set_delivery", "draft_order_show", "draft_order_cancel", "place_order", "create_complaint", "get_my_complaints" })
            Assert.DoesNotContain(n, names);
    }

    [Fact]
    public void Signed_in_customers_get_the_ordering_and_complaint_tools_with_the_right_required_fields()
    {
        var tools = Tools().Definitions(signedIn: true);
        var names = tools.Select(t => t.Name).ToList();
        foreach (var n in new[] { "estimate_delivery", "draft_order_add_item", "draft_order_set_delivery", "draft_order_show", "draft_order_cancel", "place_order", "create_complaint", "get_my_complaints" })
            Assert.Contains(n, names);
        Assert.Equal(names.Count, names.Distinct().Count());

        string[] Required(string tool) => tools.Single(t => t.Name == tool).InputSchema["required"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "product_slug", "quantity" }, Required("draft_order_add_item"));
        Assert.Equal(new[] { "ship_name", "ship_phone", "ship_address" }, Required("draft_order_set_delivery"));
        Assert.Equal(new[] { "kind", "description", "desired_resolution" }, Required("create_complaint"));
        Assert.Empty(Required("place_order"));                         // place_order takes no arguments: the draft is the order
    }

    [Fact]
    public void The_limits_come_from_the_options_and_appear_in_the_tool_description()
    {
        var tools = new AssistantTools(null!, null!, null!, null!, null!, null!, new DraftOrderStore(),
            Options.Create(new AiOptions { OrderMaxUnits = 4, OrderMaxTotalVnd = 2_000_000 }), null!);
        var add = tools.Definitions(true).Single(t => t.Name == "draft_order_add_item");
        Assert.Contains("4 items", add.Description);
        Assert.Contains("2.000.000đ", add.Description);
    }
}
