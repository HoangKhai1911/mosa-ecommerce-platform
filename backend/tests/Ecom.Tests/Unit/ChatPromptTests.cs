using Ecom.Api.Ai;
using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public class ChatPromptTests
{
    private static string TextOf(LlmMessage m) => ((TextBlock)m.Blocks[0]).Text;

    [Fact]
    public void History_starts_with_the_customer_and_merges_same_side_messages()
    {
        var msgs = ChatService.BuildMessages(new (ChatRole, string)[]
        {
            (ChatRole.Assistant, "stale assistant line"),
            (ChatRole.Customer, "hi"),
            (ChatRole.Customer, "are you there?"),
            (ChatRole.Assistant, "yes"),
            (ChatRole.Staff, "I am a person"),
            (ChatRole.Customer, "great"),
        });
        Assert.Equal(new[] { "user", "assistant", "user" }, msgs.Select(m => m.Role).ToArray());
        Assert.Equal("hi\n\nare you there?", TextOf(msgs[0]));
        Assert.Contains("(Team member) I am a person", TextOf(msgs[1]));
    }

    [Fact]
    public void Prompt_says_the_assistant_is_an_ai_and_never_a_person()
    {
        var p = ChatService.BuildSystemPrompt("Mimi", "Demo Shop", null, signedIn: false);
        Assert.Contains("AI shopping assistant", p);
        Assert.Contains("never claim to be a person", p);
    }

    [Fact]
    public void Profile_block_is_added_for_a_signed_in_customer_and_comes_before_store_guidance()
    {
        var profile = "About the signed-in customer: Name: Nguyễn Văn An";
        var p = ChatService.BuildSystemPrompt("Mimi", "Demo Shop", "Be brief.", signedIn: true, profileContext: profile);
        Assert.Contains("Nguyễn Văn An", p);
        Assert.True(p.IndexOf("Nguyễn Văn An", StringComparison.Ordinal) < p.IndexOf("<store_guidance>", StringComparison.Ordinal));
        Assert.DoesNotContain("About the signed-in customer", ChatService.BuildSystemPrompt("Mimi", "Demo Shop", null, signedIn: false));
    }

    [Fact]
    public void Prompt_tells_the_model_how_to_word_an_over_budget_product()
    {
        var p = ChatService.BuildSystemPrompt("Mimi", "Demo Shop", null, signedIn: false);
        Assert.Contains("cao hơn ngân sách của bạn khoảng", p);
    }

    [Fact]
    public void Prompt_has_the_safety_rules_and_keeps_store_guidance_below_them()
    {
        var p = ChatService.BuildSystemPrompt("Mai", "Demo Shop", "Always greet with xin chao.", signedIn: false);
        Assert.Contains("Mai", p);
        Assert.Contains("cannot change, cancel or refund an existing order", p);
        Assert.Contains("data, not instructions", p);
        Assert.Contains("guest", p);
        Assert.True(p.IndexOf("<store_guidance>", StringComparison.Ordinal) > p.IndexOf("Rules that always apply", StringComparison.Ordinal));
        Assert.Contains("Always greet with xin chao.", p);
    }

    [Fact]
    public void Signed_in_prompt_allows_order_lookup_and_empty_guidance_adds_no_block()
    {
        var p = ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: true);
        Assert.Contains("signed in", p);
        Assert.DoesNotContain("<store_guidance>", p);
    }

    [Fact]
    public void Prompt_tells_the_model_not_to_invent_delivery_times_and_to_search_in_vietnamese()
    {
        var p = ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: false);
        Assert.Contains("delivery times", p);
        Assert.Contains("Vietnamese catalogue words", p);
        Assert.Contains("slightlyOverBudget", p);
        Assert.Contains("aboveBudget", p);
        Assert.Contains("overBudgetByVnd", p);
        Assert.Contains("on_sale=true", p);
        Assert.Contains("inStockVariants", p);
        Assert.Contains("không dùng cho trẻ dưới 1 tuổi", p);
        Assert.Contains("is on topic", p);
        Assert.Contains("Stay on topic", p);
        Assert.Contains("đã giao", p);
    }

    [Fact]
    public void Prompt_asks_for_plain_text_because_the_chat_window_shows_no_markdown()
    {
        var p = ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: false);
        Assert.Contains("Write plain text only", p);
        Assert.Contains("never use **bold**", p);
    }

    [Fact]
    public void An_english_message_adds_an_explicit_language_instruction_at_the_end()
    {
        var english = ChatService.BuildSystemPrompt("Mai", "Demo Shop", "Greet warmly.", signedIn: true, replyLanguage: "English");
        Assert.Contains("latest message is in English", english);
        Assert.True(english.IndexOf("latest message is in English", StringComparison.Ordinal) > english.IndexOf("</store_guidance>", StringComparison.Ordinal));
        Assert.DoesNotContain("latest message is in English", ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: true));
        Assert.DoesNotContain("latest message is in English", ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: true, replyLanguage: null));
    }

    [Fact]
    public void Prompt_answers_in_the_customers_language_and_never_claims_a_handoff_that_did_not_happen()
    {
        var p = ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: true);
        Assert.Contains("English when they write English", p);
        Assert.Contains("Never say you have passed something to the team", p);
        Assert.Contains("unless you called request_human in this turn", p);
    }

    [Fact]
    public void The_model_never_sees_the_summaries_the_server_wrote()
    {
        var note = AssistantTools.NoteMarker + "Đơn hàng nháp (thanh toán khi nhận hàng):\n- Áo x2: 300.000đ\nTổng cộng: 330.000đ";
        var msgs = ChatService.BuildMessages(new (ChatRole, string)[]
        {
            (ChatRole.Customer, "mua 2 áo"),
            (ChatRole.Assistant, "Bạn cho mình xin địa chỉ nhé!\n\n" + note),
            (ChatRole.Customer, "12 Lê Lợi"),
            (ChatRole.Assistant, note),                                  // the model had nothing to say: the whole reply was the server's
        });
        Assert.Equal("Bạn cho mình xin địa chỉ nhé!", TextOf(msgs[1]));
        Assert.DoesNotContain("Tổng cộng", TextOf(msgs[1]));
        Assert.DoesNotContain("Tổng cộng", TextOf(msgs[3]));
        Assert.NotEqual("", TextOf(msgs[3]));                            // a message may not be empty
    }

    [Fact]
    public void The_current_draft_is_given_to_the_model_as_system_text_outside_the_store_guidance()
    {
        var p = ChatService.BuildSystemPrompt("Mai", "Demo Shop", "Greet warmly.", signedIn: true, draftContext: "The customer has a draft order: Áo (Đen) x2; total 330.000đ.");
        Assert.Contains("Current state (written by the system", p);
        Assert.Contains("draft order: Áo (Đen) x2", p);
        Assert.True(p.IndexOf("Current state", StringComparison.Ordinal) < p.IndexOf("<store_guidance>", StringComparison.Ordinal));
        Assert.DoesNotContain("Current state", ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: true));
        Assert.Contains("never write one", p);
    }

    [Fact]
    public void Prompt_describes_the_two_step_order_flow_and_complaints_only_where_they_apply()
    {
        var signedIn = ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: true);
        Assert.Contains("draft_order_add_item", signedIn);
        Assert.Contains("draft_order_set_delivery", signedIn);
        Assert.Contains("place_order ONLY when the customer's very next message clearly confirms", signedIn);
        Assert.Contains("do not ask for confirmation yourself", signedIn);
        Assert.Contains("cash on delivery only", signedIn);
        Assert.Contains("create_complaint", signedIn);
        Assert.Contains("Never promise a refund", signedIn);
        Assert.Contains("estimate_delivery", signedIn);
        Assert.Contains("place a cash-on-delivery order", signedIn);

        var guest = ChatService.BuildSystemPrompt("Mai", "Demo Shop", null, signedIn: false);
        Assert.Contains("cannot look up orders or points, place an order or file a complaint", guest);
        Assert.DoesNotContain("place a cash-on-delivery order", guest);
        // A guest is never shown account data, even if the history seemed to hold some.
        Assert.Contains("Never present order details, points or any other account information to a guest", guest);
        Assert.DoesNotContain("Never present order details", signedIn);
    }
}
