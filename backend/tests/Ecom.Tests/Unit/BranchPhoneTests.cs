using Ecom.Api.Branches;
using Ecom.Api.Common;
using Xunit;

namespace Ecom.Tests.Unit;

public class BranchPhoneTests
{
    [Theory]
    [InlineData("0901234567", "0901234567")]
    [InlineData("090 123 4567", "0901234567")]
    [InlineData("(028) 3822-1234", "02838221234")]
    [InlineData("+84 901 234 567", "+84901234567")]
    public void A_vietnamese_number_is_stored_without_separators(string input, string stored) =>
        Assert.Equal(stored, BranchesService.CleanPhone(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_phone_means_none(string? input) => Assert.Null(BranchesService.CleanPhone(input));

    [Theory]
    [InlineData("abc")]
    [InlineData("12345")]
    [InlineData("1234567890")]
    [InlineData("090123456789012")]
    public void Anything_else_is_rejected_with_a_400(string input)
    {
        var e = Assert.Throws<AppException>(() => BranchesService.CleanPhone(input));
        Assert.Equal(400, e.Status);
    }
}
