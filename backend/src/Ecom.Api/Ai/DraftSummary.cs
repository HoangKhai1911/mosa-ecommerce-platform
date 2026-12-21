using System.Globalization;
using System.Text;
using Ecom.Api.Delivery;
using Ecom.Api.Orders;

namespace Ecom.Api.Ai;

public sealed record DraftItemView(string Product, string Variant, int Quantity, long UnitPriceVnd, long LineTotalVnd);

/// <summary>What the customer is shown: built by the server from catalogue prices, never from the model's words.</summary>
public sealed record DraftView(
    IReadOnlyList<DraftItemView> Items, long SubtotalVnd, long TierDiscountVnd, string? TierName, long ShippingFeeVnd, long TotalVnd,
    DraftShipping? Shipping, string? DeliveryText, IReadOnlyList<string> Missing, IReadOnlyList<string> Problems)
{
    public bool Ready => Items.Count > 0 && Missing.Count == 0 && Problems.Count == 0;
}

/// <summary>Pure text builders for the order summary, the confirmation and the delivery lines (Vietnamese, the store's customers' language).</summary>
public static class DraftSummary
{
    public static string Vnd(long amount) => amount.ToString("#,##0", CultureInfo.InvariantCulture).Replace(',', '.') + "đ";

    public static string Date(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>"Dự kiến giao: 02/12/2026 - 03/12/2026 (Nội thành TP.HCM)" or null when the store has not set up delivery times or does not serve the address.</summary>
    public static string? DeliveryLine(DeliveryEstimate e)
    {
        if (!e.Configured || !e.Serviceable || e.Earliest is null || e.Latest is null) return null;
        var sb = new StringBuilder("Dự kiến giao: ");
        sb.Append(e.Earliest == e.Latest ? Date(e.Earliest.Value) : $"{Date(e.Earliest.Value)} - {Date(e.Latest.Value)}");
        if (!string.IsNullOrWhiteSpace(e.Zone)) sb.Append($" (khu vực {e.Zone})");
        if (e.AfterCutoff && e.CutoffHour is { } hour) sb.Append($". Đơn đặt từ {hour}h được xử lý từ ngày hôm sau");
        if (!string.IsNullOrWhiteSpace(e.Window)) sb.Append($". {e.Window.Trim()}");
        return sb.ToString();
    }

    // "\n" on every platform: AppendLine would write "\r\n" on Windows.
    private static void Line(StringBuilder sb, string text) => sb.Append(text).Append('\n');

    public static string Render(DraftView v)
    {
        var sb = new StringBuilder();
        if (v.Items.Count == 0)
        {
            sb.Append("Đơn hàng nháp hiện chưa có sản phẩm nào.");
            if (v.Problems.Count > 0) sb.Append($" Cần xử lý: {string.Join("; ", v.Problems)}.");
            return sb.ToString();
        }
        Line(sb, "Đơn hàng nháp (thanh toán khi nhận hàng):");
        foreach (var i in v.Items)
            Line(sb, $"- {i.Product}{(string.IsNullOrWhiteSpace(i.Variant) ? "" : $" ({i.Variant})")} x{i.Quantity}: {Vnd(i.LineTotalVnd)}");
        Line(sb, $"Tạm tính: {Vnd(v.SubtotalVnd)}");
        if (v.TierDiscountVnd > 0) Line(sb, $"Ưu đãi {(string.IsNullOrWhiteSpace(v.TierName) ? "thành viên" : v.TierName)}: -{Vnd(v.TierDiscountVnd)}");
        Line(sb, v.ShippingFeeVnd > 0 ? $"Phí giao hàng: {Vnd(v.ShippingFeeVnd)}" : "Phí giao hàng: miễn phí");
        Line(sb, $"Tổng cộng: {Vnd(v.TotalVnd)}");
        if (v.Shipping is { } s)
        {
            Line(sb, $"Giao tới: {s.Name}, {s.Phone}, {s.Address}");
            if (!string.IsNullOrWhiteSpace(s.Note)) Line(sb, $"Ghi chú: {s.Note}");
        }
        if (v.DeliveryText is not null) Line(sb, v.DeliveryText);
        if (v.Missing.Count > 0) Line(sb, $"Còn thiếu: {string.Join(", ", v.Missing)}.");
        if (v.Problems.Count > 0) Line(sb, $"Cần xử lý: {string.Join("; ", v.Problems)}.");
        if (v.Ready) sb.Append("Bạn trả lời \"xác nhận\" để mình đặt đơn này nhé.");
        return sb.ToString().TrimEnd();
    }

    public static string RenderPlaced(OrderDto o, string? deliveryText)
    {
        var sb = new StringBuilder();
        Line(sb, $"Đã đặt đơn thành công. Mã đơn: {o.Number}");
        foreach (var i in o.Items)
            Line(sb, $"- {i.ProductName}{(string.IsNullOrWhiteSpace(i.VariantName) ? "" : $" ({i.VariantName})")} x{i.Quantity}: {Vnd(i.LineTotalVnd)}");
        Line(sb, $"Phí giao hàng: {(o.ShippingFeeVnd > 0 ? Vnd(o.ShippingFeeVnd) : "miễn phí")}");
        Line(sb, $"Tổng thanh toán khi nhận hàng: {Vnd(o.TotalVnd)}");
        Line(sb, $"Giao tới: {o.ShipName}, {o.ShipPhone}, {o.ShipAddress}");
        if (deliveryText is not null) Line(sb, deliveryText);
        sb.Append("Cửa hàng sẽ xác nhận đơn sớm. Bạn có thể xem lại đơn trong tài khoản của mình.");
        return sb.ToString();
    }
}
