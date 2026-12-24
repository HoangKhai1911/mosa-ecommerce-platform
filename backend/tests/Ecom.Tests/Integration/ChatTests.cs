using Ecom.Api.Ai;
using Ecom.Api.Care;
using Ecom.Api.Common;
using Ecom.Api.Delivery;
using Ecom.Api.Loyalty;
using Ecom.Api.Orders;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Text.Json.Nodes;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>The assistant against a real database with a scripted model. Skipped unless ECOM_TEST_APP_CS is set.</summary>
public sealed class ChatTests : IAsyncLifetime
{
    private sealed class FakeLlm : ILlmClient
    {
        public bool IsConfigured { get; set; } = true;
        public List<LlmRequest> Requests { get; } = new();
        public Queue<Func<LlmRequest, LlmResponse>> Script { get; } = new();
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(Script.Dequeue()(request));
        }
        public void Say(string text) => Script.Enqueue(_ => new LlmResponse(new LlmBlock[] { new TextBlock(text) }, "end_turn", 10, 5));
        public void UseTool(string name, JsonObject input) =>
            Script.Enqueue(_ => new LlmResponse(new LlmBlock[] { new ToolUseBlock("tu_" + Guid.NewGuid().ToString("N")[..8], name, input) }, "tool_use", 10, 5));
        public void Fail() => Script.Enqueue(_ => throw new HttpRequestException("model down"));
    }

    private sealed class NullMailer : IMailer
    {
        public Task SendAsync(string to, string subject, string body) => Task.CompletedTask;
    }

    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly FakeLlm _llm = new();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly string _slug;
    private readonly Guid _staff = Guid.NewGuid();
    private readonly List<Guid> _users = new();

    public ChatTests() => _slug = $"c{_tenant:N}"[..20];

    private ChatService Service(int dailyLimit = 500)
    {
        var stores = new StoreResolver(_db);
        var tools = new AssistantTools(new StorefrontService(_db, stores), new OrdersService(_db), new LoyaltyService(_db),
            new CheckoutService(_db, new NullMailer(), NullLogger<CheckoutService>.Instance), new DeliveryService(_db), new ComplaintsService(_db),
            new DraftOrderStore(), Options.Create(new AiOptions()), _db);
        return new ChatService(_db, stores, _llm, tools, Options.Create(new AiOptions { DailyRepliesPerTenant = dailyLimit, FallbackMessage = "FALLBACK" }),
            NullLogger<ChatService>.Instance);
    }

    public async Task InitializeAsync()
    {
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = _slug, Name = "Chat test store", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        await _db.InTenantAsync(_tenant, ctx =>
        {
            var p = new Product { TenantId = _tenant, Name = "Blue Shirt", Slug = "blue-shirt", Status = ProductStatus.Active };
            p.Variants.Add(new Variant { TenantId = _tenant, Sku = "CHAT-1", Name = "M", PriceVnd = 150_000 });
            ctx.Products.Add(p);
            return Task.FromResult(true);
        });
        await SetGuestsAsync(true);
    }

    public async Task DisposeAsync()
    {
        await DeleteEverythingAsync();
        if (_users.Count > 0)
            await _db.UnscopedAsync(async ctx => { await ctx.Users.Where(u => _users.Contains(u.Id)).ExecuteDeleteAsync(); return true; });
    }

    private async Task DeleteEverythingAsync() =>
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.ChatMessages.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.ChatConversations.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CustomerAccounts.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.AiConfigs.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Variants.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Products.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Warehouses.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StoreSettings.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync();
            return true;
        });

    private Task SetGuestsAsync(bool anonymous) =>
        Service().SetConfigAsync(_tenant, _staff, new AiConfigRequest { AssistantName = "Mai", AllowAnonymous = anonymous }, default);

    private Task<ChatReply> GuestSend(ChatService s, string text, Guid? conv = null, string? secret = null) =>
        s.SendAsync(_slug, null, null, false, new ChatSendRequest { ConversationId = conv, Message = text }, secret, default);

    [IntegrationFact]
    public async Task A_guest_chats_and_only_the_secret_holder_can_continue()
    {
        var s = Service();
        _llm.Say("Xin chào!");
        var first = await GuestSend(s, "hello");
        Assert.Equal("Xin chào!", first.Reply);
        Assert.False(string.IsNullOrEmpty(first.Secret));

        _llm.Say("Vẫn ở đây.");
        var second = await GuestSend(s, "again", first.ConversationId, first.Secret);
        Assert.Equal("Vẫn ở đây.", second.Reply);
        Assert.Null(second.Secret); // the secret is shown only once

        var wrong = await Assert.ThrowsAsync<AppException>(() => GuestSend(s, "hi", first.ConversationId, "not-the-secret"));
        Assert.Equal(404, wrong.Status);
        var none = await Assert.ThrowsAsync<AppException>(() => GuestSend(s, "hi", first.ConversationId));
        Assert.Equal(404, none.Status);

        var thread = await s.GetThreadAsync(_slug, null, null, false, first.ConversationId, first.Secret, default);
        Assert.Equal(4, thread.Messages.Count); // 2 customer + 2 assistant
    }

    [IntegrationFact]
    public async Task Product_cards_are_added_by_the_server_for_products_the_reply_names_and_never_shown_to_the_model()
    {
        var s = Service();
        _llm.UseTool("search_products", new JsonObject { ["query"] = "shirt" });
        _llm.Say("Mình gợi ý Blue Shirt giá 150.000đ nhé.");
        var r = await GuestSend(s, "Do you sell shirts?");
        Assert.EndsWith("\n[[products:blue-shirt]]", r.Reply);
        var searchResult = _llm.Requests[1].Messages.Last().Blocks.OfType<ToolResultBlock>().Single().Content;
        Assert.Contains("\"seller\"", searchResult);                     // the assistant is told who sells the products

        _llm.Say("Vẫn ở đây.");
        var again = await GuestSend(s, "cảm ơn", r.ConversationId, r.Secret);
        var history = string.Concat(_llm.Requests.Last().Messages.SelectMany(m => m.Blocks.OfType<TextBlock>()).Select(b => b.Text));
        Assert.DoesNotContain("[[products", history);                     // the card line written by the server is cut from the history
        Assert.Equal("Vẫn ở đây.", again.Reply);                          // no product was shown in this turn: no card

        _llm.Say("Cảm ơn bạn!\n[[products:made-up]]");                    // a card line written by the model itself is dropped
        var third = await GuestSend(s, "ok", r.ConversationId, r.Secret);
        Assert.Equal("Cảm ơn bạn!", third.Reply);
    }

    [IntegrationFact]
    public async Task Tool_results_are_fed_back_and_guests_get_no_account_tools()
    {
        var s = Service();
        _llm.UseTool("search_products", new JsonObject { ["query"] = "shirt" });
        _llm.UseTool("get_my_orders", new JsonObject()); // a manipulated model asks for account data
        _llm.Say("Có áo Blue Shirt giá 150.000đ.");
        var r = await GuestSend(s, "Do you sell shirts?");
        Assert.Contains("Blue Shirt", r.Reply);

        Assert.DoesNotContain(_llm.Requests[0].Tools, t => t.Name is "get_my_orders" or "get_order_status" or "get_my_loyalty"
            or "draft_order_add_item" or "draft_order_set_delivery" or "draft_order_show" or "draft_order_cancel" or "place_order"
            or "create_complaint" or "get_my_complaints");
        Assert.Contains(_llm.Requests[0].Tools, t => t.Name == "estimate_delivery");
        var firstResult = _llm.Requests[1].Messages.Last().Blocks.OfType<ToolResultBlock>().Single().Content;
        Assert.Contains("Blue Shirt", firstResult);
        var secondResult = _llm.Requests[2].Messages.Last().Blocks.OfType<ToolResultBlock>().Single().Content;
        Assert.Contains("not signed in", secondResult);
    }

    [IntegrationFact]
    public async Task Handoff_stops_the_assistant_until_staff_hand_it_back()
    {
        var s = Service();
        _llm.UseTool("request_human", new JsonObject { ["reason"] = "Wants a refund" });
        _llm.Say("Mình đã báo nhân viên.");
        var r = await GuestSend(s, "I want a refund");
        Assert.Equal(ConversationStatus.NeedsHuman, r.Status);
        var calls = _llm.Requests.Count;

        var quiet = await GuestSend(s, "hello?", r.ConversationId, r.Secret);
        Assert.Null(quiet.Reply);
        Assert.Equal(calls, _llm.Requests.Count); // the model is not called while a human is needed

        var list = await s.ListAsync(_tenant, ConversationStatus.NeedsHuman, default);
        Assert.Contains(list, c => c.Id == r.ConversationId && c.HandoffReason == "Wants a refund");

        var thread = await s.ReplyAsync(_tenant, _staff, r.ConversationId, "Hi, I will help.", default);
        Assert.Equal(ConversationStatus.Human, thread.Status);
        Assert.Contains(thread.Messages, m => m.Role == ChatRole.Staff);

        await s.SetStatusAsync(_tenant, _staff, r.ConversationId, ConversationStatus.Ai, default);
        _llm.Say("Back again.");
        var back = await GuestSend(s, "thanks", r.ConversationId, r.Secret);
        Assert.Equal("Back again.", back.Reply);
    }

    [IntegrationFact]
    public async Task A_model_failure_falls_back_to_a_human()
    {
        var s = Service();
        _llm.Fail();
        var r = await GuestSend(s, "help");
        Assert.Equal("FALLBACK", r.Reply);
        Assert.Equal(ConversationStatus.NeedsHuman, r.Status);

        _llm.IsConfigured = false;
        var r2 = await GuestSend(s, "anyone?");
        Assert.Equal("FALLBACK", r2.Reply);
    }

    [IntegrationFact]
    public async Task An_empty_model_answer_is_retried_before_the_chat_goes_to_a_human()
    {
        var s = Service();
        _llm.Say("");                       // the model sent nothing
        _llm.Say("");                       // and nothing again when asked to answer
        _llm.Say("Mình đây, bạn cần gì?");  // the second request works
        var r = await GuestSend(s, "hello");
        Assert.Equal("Mình đây, bạn cần gì?", r.Reply);
        Assert.Equal(ConversationStatus.Ai, r.Status);
        Assert.Equal(3, _llm.Requests.Count);
    }

    [IntegrationFact]
    public async Task A_model_that_stays_silent_still_ends_with_the_fallback()
    {
        var s = Service();
        _llm.Say("");
        _llm.Say("");
        _llm.Say("");
        var r = await GuestSend(s, "hello");
        Assert.Equal("FALLBACK", r.Reply);
        Assert.Equal(ConversationStatus.NeedsHuman, r.Status);
        Assert.Equal(3, _llm.Requests.Count);
    }

    [IntegrationFact]
    public async Task An_english_customer_gets_the_fallback_and_the_handoff_note_in_english()
    {
        var s = Service();
        _llm.Fail();
        var failed = await GuestSend(s, "What colors does the cap come in?");
        Assert.Equal(new AiOptions().FallbackMessageEnglish, failed.Reply);
        Assert.Equal(ConversationStatus.NeedsHuman, failed.Status);

        _llm.UseTool("request_human", new JsonObject { ["reason"] = "Policy question" });
        _llm.Say("");                       // the model asks for a human and then says nothing
        var asked = await GuestSend(s, "What is your return policy for the shirt?");
        Assert.Equal("I have passed this chat to a team member, who will reply soon in the Staff tab.", asked.Reply);
        Assert.Equal(ConversationStatus.NeedsHuman, asked.Status);
    }

    [IntegrationFact]
    public async Task The_assistant_is_on_in_a_store_that_never_saved_any_setting()
    {
        var s = Service();
        await _db.InSystemAsync(async ctx => { await ctx.AiConfigs.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(); return true; });

        var status = await s.PublicStatusAsync(_slug, default);
        Assert.Equal("MOSA AI", status.AssistantName);       // the defaults: platform name, guests allowed
        Assert.True(status.AllowAnonymous);

        _llm.Say("Xin chào!");
        var reply = await GuestSend(s, "hello");
        Assert.Equal("Xin chào!", reply.Reply);                // no row, and still no 403: a store cannot switch the assistant off
    }

    [IntegrationFact]
    public async Task A_store_can_only_rename_the_assistant_or_ask_shoppers_to_sign_in()
    {
        var s = Service();
        var saved = await s.GetConfigAsync(_tenant, default);
        Assert.Equal("Mai", saved.AssistantName);
        Assert.Equal("Mai", (await s.PublicStatusAsync(_slug, default)).AssistantName);

        await SetGuestsAsync(false);                           // members only: guests are asked to sign in, the assistant is still on
        var members = await Assert.ThrowsAsync<AppException>(() => GuestSend(s, "hi"));
        Assert.Equal(401, members.Status);
        Assert.False((await s.PublicStatusAsync(_slug, default)).AllowAnonymous);
    }

    [IntegrationFact]
    public async Task The_daily_limit_hands_over_to_staff_without_calling_the_model()
    {
        var s = Service(dailyLimit: 1);
        _llm.Say("First answer.");
        await GuestSend(s, "one");
        var calls = _llm.Requests.Count;

        var second = await GuestSend(s, "two"); // a new conversation, but the store has used up its replies
        Assert.Equal("FALLBACK", second.Reply);
        Assert.Equal(ConversationStatus.NeedsHuman, second.Status);
        Assert.Equal(calls, _llm.Requests.Count);
    }

    [IntegrationFact]
    public async Task Staff_cannot_reach_another_stores_conversation()
    {
        var s = Service();
        _llm.Say("ok");
        var r = await GuestSend(s, "hello");
        var otherTenant = Guid.NewGuid(); // RLS scopes every query: this tenant sees nothing
        var ex = await Assert.ThrowsAsync<AppException>(() => s.GetStaffThreadAsync(otherTenant, r.ConversationId, default));
        Assert.Equal(404, ex.Status);
    }

    private async Task<Guid> NewCustomerAsync()
    {
        var user = await _db.UnscopedAsync(ctx =>
        {
            var u = new User { Email = $"chat-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.Customer };
            ctx.Users.Add(u);
            return Task.FromResult(u.Id);
        });
        _users.Add(user);
        await _db.InTenantAsync(_tenant, ctx =>
        {
            ctx.CustomerAccounts.Add(new CustomerAccount { TenantId = _tenant, UserId = user, FullName = "Nguyen An", Phone = "0901234567" });
            return Task.FromResult(true);
        });
        return user;
    }

    private Task<ChatReply> SignedInSend(ChatService s, Guid user, string text, Guid? conv = null) =>
        s.SendAsync(_slug, user, _tenant, true, new ChatSendRequest { ConversationId = conv, Message = text }, null, default);

    [IntegrationFact]
    public async Task A_signed_in_customer_gets_the_open_chat_back_and_a_new_chat_knows_what_the_team_said()
    {
        var s = Service();
        var user = await NewCustomerAsync();
        var stranger = await NewCustomerAsync();

        _llm.UseTool("request_human", new JsonObject { ["reason"] = "Wants to change the size of a shirt" });
        _llm.Say("Mình đã báo nhân viên.");
        var first = await SignedInSend(s, user, "Cho mình nói chuyện với nhân viên về việc đổi size áo");
        Assert.Equal(ConversationStatus.NeedsHuman, first.Status);
        await s.ReplyAsync(_tenant, _staff, first.ConversationId, "Chào bạn, shop đổi size L cho bạn nhé, bạn gửi ảnh áo giúp shop.", default);

        // Another browser or device: the conversation with the team is kept on the server and comes back in the Staff tab, staff reply included.
        var history = await s.GetStaffHistoryAsync(_slug, user, _tenant, true, default);
        var kept = Assert.Single(history.Conversations);
        Assert.Equal(first.ConversationId, kept.ConversationId);
        Assert.Equal(ConversationStatus.Human, kept.Status);
        Assert.Contains(kept.Messages, m => m.Role == ChatRole.Staff && m.Text.Contains("đổi size L"));
        Assert.Empty((await s.GetStaffHistoryAsync(_slug, stranger, _tenant, true, default)).Conversations);   // nobody else's chat
        Assert.Empty((await s.GetStaffHistoryAsync(_slug, null, null, false, default)).Conversations);          // and guests have none
        // The assistant tab has nothing to restore: the chat was handed over, so it starts clean.
        Assert.Null((await s.GetLatestThreadAsync(_slug, user, _tenant, true, default)).Thread);

        // The team closes it: it stays in the history (marked closed), and a new chat with the assistant starts with what was said.
        await s.SetStatusAsync(_tenant, _staff, first.ConversationId, ConversationStatus.Closed, default);
        Assert.Equal(ConversationStatus.Closed, Assert.Single((await s.GetStaffHistoryAsync(_slug, user, _tenant, true, default)).Conversations).Status);
        Assert.Null((await s.GetLatestThreadAsync(_slug, user, _tenant, true, default)).Thread);

        _llm.Say("Chào bạn!");
        var second = await SignedInSend(s, user, "Mình hỏi lại về vụ đổi size hôm trước");
        Assert.NotEqual(first.ConversationId, second.ConversationId);
        var system = _llm.Requests.Last().System;
        Assert.Contains("Earlier support conversation", system);
        Assert.Contains("shop đổi size L cho bạn", system);
        Assert.Contains("Status: closed by the team.", system);

        // Somebody who never spoke with the team, and guests, get no such block.
        _llm.Say("Chào bạn!");
        await SignedInSend(s, stranger, "Xin chào");
        Assert.DoesNotContain("Earlier support conversation", _llm.Requests.Last().System);
        _llm.Say("Hi");
        await GuestSend(s, "hello");
        Assert.DoesNotContain("Earlier support conversation", _llm.Requests.Last().System);
    }

    [IntegrationFact]
    public async Task A_follow_up_in_the_same_chat_does_not_repeat_the_earlier_support_block()
    {
        var s = Service();
        var user = await NewCustomerAsync();
        _llm.Say("Chào bạn!");
        var first = await SignedInSend(s, user, "Xin chào");
        await s.ReplyAsync(_tenant, _staff, first.ConversationId, "Shop đây ạ.", default);
        await s.SetStatusAsync(_tenant, _staff, first.ConversationId, ConversationStatus.Ai, default);

        _llm.Say("Còn đây.");
        await SignedInSend(s, user, "Cảm ơn shop", first.ConversationId);
        // The conversation itself carries the team's lines (tagged), so no second copy is added to the prompt.
        Assert.DoesNotContain("Earlier support conversation", _llm.Requests.Last().System);
        var history = string.Concat(_llm.Requests.Last().Messages.SelectMany(m => m.Blocks.OfType<TextBlock>()).Select(b => b.Text));
        Assert.Contains("(Team member) Shop đây ạ.", history);
    }

    private Task<ChatReply> ToStaff(ChatService s, Guid? user, string text, Guid? conv = null, string? secret = null) =>
        s.SendAsync(_slug, user, user is null ? null : _tenant, user is not null, new ChatSendRequest { ConversationId = conv, Message = text, ToStaff = true }, secret, default);

    [IntegrationFact]
    public async Task A_customer_can_write_to_the_team_directly_and_the_assistant_stays_out_of_it()
    {
        var s = Service();
        var user = await NewCustomerAsync();

        var first = await ToStaff(s, user, "Cho mình hỏi nhân viên về đơn hàng");
        Assert.Equal(ConversationStatus.NeedsHuman, first.Status);
        Assert.Null(first.Reply);
        Assert.Empty(_llm.Requests);                       // no model call at all
        var row = Assert.Single(await s.ListAsync(_tenant, ConversationStatus.NeedsHuman, default));
        Assert.Equal(ChatService.ReasonCustomerWroteToStaff, row.HandoffReason);

        await s.ReplyAsync(_tenant, _staff, first.ConversationId, "Chào bạn, shop nghe đây ạ.", default);
        var again = await ToStaff(s, user, "Đơn OD1 giao khi nào vậy shop?", first.ConversationId);
        Assert.Equal(ConversationStatus.Human, again.Status);
        Assert.Null(again.Reply);
        Assert.Empty(_llm.Requests);

        var thread = Assert.Single((await s.GetStaffHistoryAsync(_slug, user, _tenant, true, default)).Conversations);
        Assert.Equal(new[] { ChatRole.Customer, ChatRole.Staff, ChatRole.Customer }, thread.Messages.Select(m => m.Role).ToArray());
        Assert.Null((await s.GetLatestThreadAsync(_slug, user, _tenant, true, default)).Thread);   // never mixed into the assistant tab
    }

    [IntegrationFact]
    public async Task A_guest_can_write_to_the_team_and_read_the_answer_with_the_secret()
    {
        var s = Service();
        var first = await ToStaff(s, null, "Xin chào shop, mình muốn hỏi về bảo hành");
        Assert.NotNull(first.Secret);
        Assert.Equal(ConversationStatus.NeedsHuman, first.Status);
        Assert.Empty(_llm.Requests);

        await s.ReplyAsync(_tenant, _staff, first.ConversationId, "Shop hỗ trợ bạn ngay ạ.", default);
        var thread = await s.GetThreadAsync(_slug, null, null, false, first.ConversationId, first.Secret, default);
        Assert.Contains(thread.Messages, m => m.Role == ChatRole.Staff);
        var wrong = await Assert.ThrowsAsync<AppException>(() => s.GetThreadAsync(_slug, null, null, false, first.ConversationId, "not-the-secret", default));
        Assert.Equal(404, wrong.Status);
        Assert.Empty((await s.GetStaffHistoryAsync(_slug, null, null, false, default)).Conversations);   // the server cannot list a guest's chats
    }

    [IntegrationFact]
    public async Task The_assistant_tab_and_the_staff_tab_do_not_mix()
    {
        var s = Service();
        var user = await NewCustomerAsync();

        // A chat with the assistant only: restored in the assistant tab, absent from the staff history.
        _llm.Say("Chào bạn, mình giúp được gì?");
        var ai = await SignedInSend(s, user, "Xin chào");
        Assert.Equal(ConversationStatus.Ai, ai.Status);
        Assert.Equal(ai.ConversationId, (await s.GetLatestThreadAsync(_slug, user, _tenant, true, default)).Thread!.ConversationId);
        Assert.Empty((await s.GetStaffHistoryAsync(_slug, user, _tenant, true, default)).Conversations);

        // The assistant brings the team in: that chat moves to the staff history and the assistant tab has nothing left to restore.
        _llm.UseTool("request_human", new JsonObject { ["reason"] = "Wants to talk to a person" });
        _llm.Say("Mình đã báo nhân viên rồi nhé.");
        var handed = await SignedInSend(s, user, "Cho mình gặp nhân viên", ai.ConversationId);
        Assert.Equal(ConversationStatus.NeedsHuman, handed.Status);
        Assert.Null((await s.GetLatestThreadAsync(_slug, user, _tenant, true, default)).Thread);
        var thread = Assert.Single((await s.GetStaffHistoryAsync(_slug, user, _tenant, true, default)).Conversations);
        Assert.Equal(ai.ConversationId, thread.ConversationId);
        Assert.Contains(thread.Messages, m => m.Role == ChatRole.Assistant && m.Text.Contains("báo nhân viên"));   // what the assistant said travels with it

        // A new question to the assistant is a new, separate conversation.
        _llm.Say("Mình đây!");
        var fresh = await SignedInSend(s, user, "Mình hỏi thêm về áo");
        Assert.NotEqual(ai.ConversationId, fresh.ConversationId);
        Assert.Equal(fresh.ConversationId, (await s.GetLatestThreadAsync(_slug, user, _tenant, true, default)).Thread!.ConversationId);
        Assert.Single((await s.GetStaffHistoryAsync(_slug, user, _tenant, true, default)).Conversations);
    }

    [IntegrationFact]
    public async Task A_closed_chat_cannot_be_written_to_and_a_handed_back_one_goes_to_the_team_again()
    {
        var s = Service();
        var user = await NewCustomerAsync();

        var first = await ToStaff(s, user, "Câu hỏi thứ nhất");
        await s.SetStatusAsync(_tenant, _staff, first.ConversationId, ConversationStatus.Closed, default);
        var closed = await Assert.ThrowsAsync<AppException>(() => ToStaff(s, user, "Còn nữa", first.ConversationId));
        Assert.Equal(409, closed.Status);                  // the browser then opens a new conversation instead

        var second = await ToStaff(s, user, "Câu hỏi thứ hai");
        Assert.NotEqual(first.ConversationId, second.ConversationId);
        await s.ReplyAsync(_tenant, _staff, second.ConversationId, "Shop trả lời đây.", default);
        await s.SetStatusAsync(_tenant, _staff, second.ConversationId, ConversationStatus.Ai, default);   // handed back to the assistant

        var again = await ToStaff(s, user, "Nhờ nhân viên xem lại giúp mình", second.ConversationId);
        Assert.Equal(ConversationStatus.NeedsHuman, again.Status);
        Assert.Null(again.Reply);
        Assert.Empty(_llm.Requests);

        var all = (await s.GetStaffHistoryAsync(_slug, user, _tenant, true, default)).Conversations;
        Assert.Equal(new[] { first.ConversationId, second.ConversationId }, all.Select(c => c.ConversationId).ToArray());   // oldest first
        Assert.Equal(new[] { ConversationStatus.Closed, ConversationStatus.NeedsHuman }, all.Select(c => c.Status).ToArray());
    }

    [IntegrationFact]
    public async Task A_chat_of_an_account_cannot_be_read_or_continued_after_signing_out_or_by_another_account()
    {
        var s = Service();
        var user = await NewCustomerAsync();
        var stranger = await NewCustomerAsync();

        // The customer chats while signed in. The secret handed out with the first reply stays in the browser after sign-out.
        _llm.Say("Đơn gần nhất của bạn là OD-1, tổng 150.000đ.");
        var mine = await SignedInSend(s, user, "Cho mình xem đơn hàng gần đây");
        Assert.False(string.IsNullOrEmpty(mine.Secret));

        // Signed out: a guest holding the id and the secret gets nothing, and the model is never given that history.
        var calls = _llm.Requests.Count;
        var asGuest = await Assert.ThrowsAsync<AppException>(() => GuestSend(s, "Đơn hàng của tôi đâu?", mine.ConversationId, mine.Secret));
        Assert.Equal(404, asGuest.Status);
        Assert.Equal(calls, _llm.Requests.Count);
        var readAsGuest = await Assert.ThrowsAsync<AppException>(() => s.GetThreadAsync(_slug, null, null, false, mine.ConversationId, mine.Secret, default));
        Assert.Equal(404, readAsGuest.Status);

        // Another account cannot open it either, with or without the secret.
        var asStranger = await Assert.ThrowsAsync<AppException>(() => SignedInSend(s, stranger, "xin chào", mine.ConversationId));
        Assert.Equal(404, asStranger.Status);
        var readAsStranger = await Assert.ThrowsAsync<AppException>(() => s.GetThreadAsync(_slug, stranger, _tenant, true, mine.ConversationId, mine.Secret, default));
        Assert.Equal(404, readAsStranger.Status);

        // The owner still can, without any secret (also from another device).
        _llm.Say("Vẫn ở đây.");
        var again = await SignedInSend(s, user, "cảm ơn", mine.ConversationId);
        Assert.Equal("Vẫn ở đây.", again.Reply);
        var thread = await s.GetThreadAsync(_slug, user, _tenant, true, mine.ConversationId, null, default);
        Assert.Equal(4, thread.Messages.Count);   // 2 customer + 2 assistant
    }

    [IntegrationFact]
    public async Task What_a_guest_typed_does_not_follow_the_shopper_into_the_account_after_signing_in()
    {
        var s = Service();
        var user = await NewCustomerAsync();

        _llm.Say("Chào bạn!");
        var guest = await GuestSend(s, "Mình là khách, hỏi về áo sơ mi");
        Assert.False(string.IsNullOrEmpty(guest.Secret));

        // The shopper signs in and a browser that still offers the guest conversation is refused: nothing is continued, nothing reaches the model.
        var calls = _llm.Requests.Count;
        var refused = await Assert.ThrowsAsync<AppException>(() => SignedInSend(s, user, "Cho mình xem đơn hàng", guest.ConversationId));
        Assert.Equal(404, refused.Status);
        Assert.Equal(calls, _llm.Requests.Count);
        var readRefused = await Assert.ThrowsAsync<AppException>(() => s.GetThreadAsync(_slug, user, _tenant, true, guest.ConversationId, guest.Secret, default));
        Assert.Equal(404, readRefused.Status);

        // The account starts its own conversation, which holds nothing of the guest's one.
        _llm.Say("Đây là các đơn của bạn.");
        var mine = await SignedInSend(s, user, "Cho mình xem đơn hàng");
        Assert.NotEqual(guest.ConversationId, mine.ConversationId);
        var history = string.Concat(_llm.Requests.Last().Messages.SelectMany(m => m.Blocks.OfType<TextBlock>()).Select(b => b.Text));
        Assert.DoesNotContain("áo sơ mi", history);
        Assert.Equal(mine.ConversationId, (await s.GetLatestThreadAsync(_slug, user, _tenant, true, default)).Thread!.ConversationId);

        // Signed out again, the guest conversation is still theirs.
        _llm.Say("Vẫn ở đây.");
        var back = await GuestSend(s, "tiếp nhé", guest.ConversationId, guest.Secret);
        Assert.Equal("Vẫn ở đây.", back.Reply);
    }
}
