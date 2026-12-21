using Ecom.Api.Ai;
using Xunit;

namespace Ecom.Tests.Unit;

public class ChatReplyWordingTests
{
    [Theory]
    [InlineData("Nón lưỡi trai cotton: 149.000 VND (in-stock variant: Đen)", "Nón lưỡi trai cotton: 149.000 VND (option still available: Đen)")]
    [InlineData("Here are the in-stock variants: Đen, Trắng", "Here are the options still available: Đen, Trắng")]
    [InlineData("inStockVariants: Đen", "options still available: Đen")]
    [InlineData("The sold-out variant is Xanh", "The sold-out option is Xanh")]
    [InlineData("Còn hàng màu Đen", "Còn hàng màu Đen")]
    [InlineData("", "")]
    public void Internal_field_names_are_reworded(string input, string expected) =>
        Assert.Equal(expected, ChatService.HideInternalTerms(input));

    [Theory]
    [InlineData("Áo thun giá 890000 VND nhé", "Áo thun giá 890.000 VND nhé")]
    [InlineData("The shirt costs 890000 VND.", "The shirt costs 890,000 VND.")]
    [InlineData("Giá 149.000 VND", "Giá 149.000 VND")]
    [InlineData("Giá 1250000đ", "Giá 1.250.000đ")]
    [InlineData("Chỉ còn 500 VND", "Chỉ còn 500 VND")]
    [InlineData("từ ngày 11/12/2026 đến ngày 12/12/2026", "từ ngày 11/12/2026 đến ngày 12/12/2026")]
    [InlineData("Năm 2026 đã qua", "Năm 2026 đã qua")]
    [InlineData("Giá 299000 đồng nhé", "Giá 299.000 đồng nhé")]
    [InlineData("Giá 299000đ, giao nhanh", "Giá 299.000đ, giao nhanh")]
    [InlineData("", "")]
    public void Bare_prices_are_grouped_in_thousands(string input, string expected) =>
        Assert.Equal(expected, ChatService.FormatPrices(input));
}
