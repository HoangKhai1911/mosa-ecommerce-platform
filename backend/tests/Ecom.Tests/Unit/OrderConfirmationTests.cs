using Ecom.Api.Ai;
using Xunit;

namespace Ecom.Tests.Unit;

/// <summary>A wrong "yes" places an order nobody asked for, so the rules lean towards "no".</summary>
public class OrderConfirmationTests
{
    [Theory]
    [InlineData("xác nhận")]
    [InlineData("Xác nhận ạ")]
    [InlineData("xac nhan")]
    [InlineData("ok")]
    [InlineData("OK")]
    [InlineData("Ok đặt đi")]
    [InlineData("oke")]
    [InlineData("đặt đi")]
    [InlineData("đặt luôn nhé")]
    [InlineData("Đặt hàng đi shop")]
    [InlineData("chốt đơn")]
    [InlineData("Vâng")]
    [InlineData("vâng ạ")]
    [InlineData("dạ")]
    [InlineData("Dạ đặt giúp mình nhé")]
    [InlineData("đồng ý")]
    [InlineData("đúng rồi")]
    [InlineData("yes")]
    [InlineData("yes please")]
    [InlineData("Confirm")]
    [InlineData("ok thanks")]
    public void Clear_confirmations_are_accepted(string message) => Assert.True(OrderConfirmation.IsAffirmative(message));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("không")]
    [InlineData("không đặt nữa")]
    [InlineData("chưa, để mình xem lại")]
    [InlineData("ok nhưng đổi sang size L")]
    [InlineData("đổi địa chỉ")]
    [InlineData("thêm một cái nữa nhé")]
    [InlineData("bớt đi 1 cái")]
    [InlineData("đừng đặt")]
    [InlineData("khoan đã")]
    [InlineData("thôi")]
    [InlineData("hủy đi")]
    [InlineData("ok vậy phí ship bao nhiêu")]
    [InlineData("đặt rồi à?")]
    [InlineData("ok?")]
    [InlineData("cảm ơn")]
    [InlineData("cho mình hỏi")]
    [InlineData("đơn này đặt cho bạn mình")]
    [InlineData("đặt cái màu khác")]
    [InlineData("yes but change the size")]
    [InlineData("no")]
    [InlineData("không đúng")]
    [InlineData("sai địa chỉ rồi")]
    [InlineData("đã đặt rồi")]
    [InlineData("ok mình muốn đổi số điện thoại sang 0912345678 trước khi đặt")]   // longer than a plain confirmation
    public void Questions_refusals_and_changes_are_rejected(string message) => Assert.False(OrderConfirmation.IsAffirmative(message));

    [Fact]
    public void Null_is_not_a_confirmation() => Assert.False(OrderConfirmation.IsAffirmative(null));

    [Fact]
    public void A_single_unclear_word_is_not_enough()
    {
        Assert.False(OrderConfirmation.IsAffirmative("xác"));        // half of "xác nhận"
        Assert.False(OrderConfirmation.IsAffirmative("đồng"));
        Assert.False(OrderConfirmation.IsAffirmative("rồi"));
    }
}
