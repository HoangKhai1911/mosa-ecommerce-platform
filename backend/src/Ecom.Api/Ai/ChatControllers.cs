using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecom.Api.Ai;

/// <summary>Shopper side of the assistant. Guests are allowed (if the store permits) and identified by a per-conversation secret.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/store/{storeSlug}/chat")]
public sealed class ShopChatController : ControllerBase
{
    private readonly ChatService _chat;
    public ShopChatController(ChatService chat) => _chat = chat;

    // A token only counts when it is a customer token; the service also checks that it belongs to this very store.
    private (Guid? UserId, Guid? TenantId, bool IsCustomer) Caller()
    {
        if (User.Identity?.IsAuthenticated == true)
            return (User.UserId(), User.TenantId(), User.FindFirst("utype")?.Value == nameof(UserType.Customer));
        // A token was sent but the server did not accept it (it has expired): answer 401 so the browser renews it and tries again.
        // Without this a signed-in customer was silently treated as a guest, and the assistant said "you are not signed in".
        if (Request.Headers.Authorization.Count > 0) throw new AppException(401, "Your session has expired. Please sign in again.");
        return (null, null, false);
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(string storeSlug, CancellationToken ct) => Ok(await _chat.PublicStatusAsync(storeSlug, ct));

    [HttpPost, EnableRateLimiting("chat")]
    public async Task<IActionResult> Send(string storeSlug, ChatSendRequest dto, [FromHeader(Name = "X-Chat-Secret")] string? secret, CancellationToken ct)
    {
        var c = Caller();
        return Ok(await _chat.SendAsync(storeSlug, c.UserId, c.TenantId, c.IsCustomer, dto, secret, ct));
    }

    /// <summary>The signed-in customer's latest open conversation with the assistant, so the chat window can pick up where they left off, also on another device.</summary>
    [HttpGet("latest"), EnableRateLimiting("chat")]
    public async Task<IActionResult> Latest(string storeSlug, CancellationToken ct)
    {
        var c = Caller();
        return Ok(await _chat.GetLatestThreadAsync(storeSlug, c.UserId, c.TenantId, c.IsCustomer, ct));
    }

    /// <summary>The signed-in customer's conversations with the team (the "Staff" tab), saved so they can read them again at any time.</summary>
    [HttpGet("staff"), EnableRateLimiting("chat")]
    public async Task<IActionResult> StaffHistory(string storeSlug, CancellationToken ct)
    {
        var c = Caller();
        return Ok(await _chat.GetStaffHistoryAsync(storeSlug, c.UserId, c.TenantId, c.IsCustomer, ct));
    }

    [HttpGet("{id:guid}"), EnableRateLimiting("chat")]
    public async Task<IActionResult> Thread(string storeSlug, Guid id, [FromHeader(Name = "X-Chat-Secret")] string? secret, CancellationToken ct)
    {
        var c = Caller();
        return Ok(await _chat.GetThreadAsync(storeSlug, c.UserId, c.TenantId, c.IsCustomer, id, secret, ct));
    }
}

/// <summary>Store side: inbox for handed-over conversations and the assistant's settings.</summary>
[ApiController]
[Route("api")]
public sealed class StaffChatController : ControllerBase
{
    private readonly ChatService _chat;
    public StaffChatController(ChatService chat) => _chat = chat;

    [HttpGet("ai/config"), RequirePermissions("ai.configure")]
    public async Task<IActionResult> GetConfig(CancellationToken ct) => Ok(await _chat.GetConfigAsync(User.RequireTenantId(), ct));

    [HttpPut("ai/config"), RequirePermissions("ai.configure")]
    public async Task<IActionResult> SetConfig(AiConfigRequest dto, CancellationToken ct) =>
        Ok(await _chat.SetConfigAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpGet("chat/conversations"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> List([FromQuery] ConversationStatus? status, CancellationToken ct) =>
        Ok(await _chat.ListAsync(User.RequireTenantId(), status, ct));

    [HttpGet("chat/conversations/{id:guid}"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await _chat.GetStaffThreadAsync(User.RequireTenantId(), id, ct));

    [HttpPost("chat/conversations/{id:guid}/reply"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> Reply(Guid id, StaffReplyRequest dto, CancellationToken ct) =>
        Ok(await _chat.ReplyAsync(User.RequireTenantId(), User.UserId(), id, dto.Text, ct));

    [HttpPost("chat/conversations/{id:guid}/close"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> Close(Guid id, CancellationToken ct)
    {
        await _chat.SetStatusAsync(User.RequireTenantId(), User.UserId(), id, ConversationStatus.Closed, ct);
        return NoContent();
    }

    /// <summary>Hand a conversation back to the assistant.</summary>
    [HttpPost("chat/conversations/{id:guid}/resume-ai"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> ResumeAi(Guid id, CancellationToken ct)
    {
        await _chat.SetStatusAsync(User.RequireTenantId(), User.UserId(), id, ConversationStatus.Ai, ct);
        return NoContent();
    }
}
