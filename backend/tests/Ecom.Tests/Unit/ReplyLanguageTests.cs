using Ecom.Api.Ai;
using Xunit;

namespace Ecom.Tests.Unit;

public class ReplyLanguageTests
{
    [Theory]
    [InlineData("Hello! What colors does the cap come in?")]
    [InlineData("Hi, how long does delivery to District 1 take?")]
    [InlineData("Do you have a black polo shirt and how much is it?")]
    [InlineData("I want to order 1 black cap, deliver to Tran Binh, 5 Nguyen Hue")]
    [InlineData("How do I order?")]
    [InlineData("what is the price")]
    [InlineData("I would like to order 1 white cap. Deliver to Tran Binh, 0987654321, 5 Nguyen Hue, District 1, Ho Chi Minh City")]
    [InlineData("Please send two shirts to Minh Anh, I want them quickly")]
    [InlineData("Can you deliver to Nha Trang? How many days?")]                                 // "Nha" is a place here, not Vietnamese chat
    [InlineData("Do you ship to Cho Lon, Gia Lai or Quan 1? I would like the cap")]
    [InlineData("Hi!\nHow much is the cap, and do you deliver to Nha Be?")]
    public void Clear_english_is_detected(string message) => Assert.Equal("English", ReplyLanguage.Detect(message));

    [Theory]
    [InlineData("Cho mình xin giá nón lưỡi trai")]                    // Vietnamese with diacritics
    [InlineData("co ao thun mau den khong shop")]                      // Vietnamese without diacritics
    [InlineData("cho minh dat 1 non luoi trai mau den")]
    [InlineData("Mình muốn order 1 cap đen")]                          // mixed, with Vietnamese letters
    [InlineData("What size do you have, shop?")]                       // "shop" is a Vietnamese word here
    [InlineData("the nao")]                                            // "thế nào" without diacritics
    [InlineData("co giao Nha Trang khong shop")]                       // a place name does not hide the Vietnamese words around it
    [InlineData("Shop co ao thun khong")]                              // a capital at the start of a sentence is still a word
    [InlineData("Do you have the cap? Khong")]                         // a sentence that starts with a Vietnamese word is not a name
    [InlineData("xác nhận")]
    [InlineData("ok")]
    [InlineData("hello")]
    [InlineData("yes, please confirm")]                                // only one distinctive English word
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Everything_else_keeps_the_default(string? message) => Assert.Null(ReplyLanguage.Detect(message));

    private const string EnglishOrder = "I would like to order 1 white cap. Deliver to Tran Binh, 5 Nguyen Hue, District 1, Ho Chi Minh City";

    [Theory]
    [InlineData("yes, please confirm")]
    [InlineData("ok")]
    [InlineData("0987654321")]
    public void A_short_neutral_message_keeps_the_language_of_the_conversation(string message)
        => Assert.Equal("English", ReplyLanguage.Detect(message, new[] { "ok", EnglishOrder, "Cho mình xin giá nón" }));

    [Fact]
    public void The_most_recent_message_that_shows_a_language_decides()
    {
        // newest first: neutral, neutral, then Vietnamese beats the older English one
        Assert.Null(ReplyLanguage.Detect("ok", new[] { "ok", "hello", "Cho mình xin giá nón", EnglishOrder }));
        Assert.Equal("English", ReplyLanguage.Detect("ok", new[] { "ok", "hello", "What colors does the cap come in?", "Cho mình xin giá nón" }));
    }

    [Fact]
    public void The_current_message_wins_over_the_history()
    {
        Assert.Equal("English", ReplyLanguage.Detect("What is the price of the shirt?", new[] { "Cho mình xin giá nón" }));
        Assert.Null(ReplyLanguage.Detect("xác nhận", new[] { EnglishOrder }));             // Vietnamese letters: the customer switched language
        Assert.Null(ReplyLanguage.Detect("Cho mình hỏi giá", new[] { EnglishOrder }));
    }

    [Fact]
    public void Without_history_a_neutral_message_stays_default()
    {
        Assert.Null(ReplyLanguage.Detect("ok"));
        Assert.Null(ReplyLanguage.Detect("ok", Array.Empty<string>()));
        Assert.Null(ReplyLanguage.Detect("ok", new[] { "ok", "hello" }));
    }
}
