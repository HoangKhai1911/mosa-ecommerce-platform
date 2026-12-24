namespace Ecom.Domain;

/// <summary>
/// Per-store assistant settings: its name, the store's own guidance and whether guests may chat. There is no switch to turn the assistant off:
/// the assistant serves the shoppers of every store, so a store that never saved a setting uses the defaults below.
/// </summary>
public class AiConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string AssistantName { get; set; } = "MOSA AI";
    /// <summary>Extra guidance from the store (tone, policies). Lower priority than the platform's safety rules.</summary>
    public string? Instructions { get; set; }
    /// <summary>When false, only signed-in shoppers can chat.</summary>
    public bool AllowAnonymous { get; set; } = true;
}

public class ChatConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>Set when a signed-in shopper started it: only that shopper can open it (the secret does not open it). Null for a guest's conversation.</summary>
    public Guid? CustomerAccountId { get; set; }
    /// <summary>SHA-256 (hex) of the secret handed to the browser that started the conversation. It opens a guest's conversation, and only while nobody is signed in.</summary>
    public string SecretHash { get; set; } = "";
    public ConversationStatus Status { get; set; } = ConversationStatus.Ai;
    public string? HandoffReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;
}

public class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ConversationId { get; set; }
    public ChatRole Role { get; set; }
    public string Text { get; set; } = "";
    public Guid? StaffUserId { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
