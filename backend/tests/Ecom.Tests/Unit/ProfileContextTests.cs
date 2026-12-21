using Ecom.Api.Ai;
using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public class ProfileContextTests
{
    private static AssistantTools.ProfileFacts Facts(int delivered = 2, bool loyalty = true) => new(
        "Nguyễn Văn An", delivered,
        new[]
        {
            new AssistantTools.ProfileOrder("OD261207-ABC123", OrderStatus.Delivered, new DateTime(2026, 12, 7),
                new[] { new AssistantTools.ProfileLine("Áo polo nam vải cá sấu", "Xanh rêu / L", 1) }),
        },
        loyalty, "Bạc", 611, 100, "Vàng", 1_200_000);

    [Theory]
    [InlineData("Nguyễn Văn An", "An")]
    [InlineData("  Trần  Thị Mai ", "Mai")]
    [InlineData("Boy", "Boy")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Given_name_is_the_last_word(string? full, string expected) =>
        Assert.Equal(expected, AssistantTools.GivenName(full));

    [Fact]
    public void First_turn_asks_for_a_greeting_by_name_and_later_turns_do_not()
    {
        var first = AssistantTools.DescribeProfile(Facts(), firstTurn: true);
        var later = AssistantTools.DescribeProfile(Facts(), firstTurn: false);
        Assert.Contains("begin your reply with a short greeting by name", first);
        Assert.Contains("given name: An", first);
        Assert.Contains("do not greet by name again", later);
        Assert.DoesNotContain("begin your reply with a short greeting", later);
    }

    [Fact]
    public void Past_orders_and_loyalty_are_listed_without_contact_details()
    {
        var text = AssistantTools.DescribeProfile(Facts(), firstTurn: true);
        Assert.Contains("Áo polo nam vải cá sấu (Xanh rêu / L) x1", text);
        Assert.Contains("07/12/2026", text);
        Assert.Contains("tier Bạc, 611 points", text);
        Assert.Contains("1200000 VND more spend reaches tier Vàng", text);
        Assert.Contains("never read out a phone number or an address", text);
    }

    [Fact]
    public void A_customer_without_delivered_orders_is_treated_as_new()
    {
        var text = AssistantTools.DescribeProfile(Facts(delivered: 0, loyalty: false) with { Recent = Array.Empty<AssistantTools.ProfileOrder>() }, firstTurn: true);
        Assert.Contains("new or first-time customer", text);
        Assert.DoesNotContain("Loyalty:", text);
        Assert.Contains("do not invent a history", text);
    }

    [Fact]
    public void Only_six_purchase_lines_are_shown()
    {
        var lines = Enumerable.Range(1, 10).Select(i => new AssistantTools.ProfileLine($"Item {i}", "M", 1)).ToList();
        var f = Facts() with { Recent = new[] { new AssistantTools.ProfileOrder("OD1", OrderStatus.Delivered, DateTime.UtcNow, lines) } };
        var text = AssistantTools.DescribeProfile(f, firstTurn: false);
        Assert.Contains("Item 6 (M) x1", text);
        Assert.DoesNotContain("Item 7", text);
    }
}
