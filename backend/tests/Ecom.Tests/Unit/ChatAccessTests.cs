using System.Security.Cryptography;
using System.Text;
using Ecom.Api.Ai;
using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

/// <summary>Who may open a chat conversation: the identity that started it and nobody else. Needs no database.</summary>
public class ChatAccessTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    private static ChatConversation AccountChat(Guid owner) => new() { CustomerAccountId = owner, SecretHash = Hash(Secret) };
    private static ChatConversation GuestChat() => new() { CustomerAccountId = null, SecretHash = Hash(Secret) };

    [Fact]
    public void A_conversation_of_an_account_opens_for_that_account()
    {
        Assert.True(ChatService.CanAccess(AccountChat(Owner), Owner, null));
        Assert.True(ChatService.CanAccess(AccountChat(Owner), Owner, "any secret"));
        Assert.False(ChatService.CanAccess(AccountChat(Owner), Other, null));
    }

    [Fact]
    public void The_secret_of_an_account_conversation_opens_it_for_nobody_else()
    {
        // The bug: after signing out, the browser still held the id and the secret and carried on with the account's conversation as a guest.
        Assert.False(ChatService.CanAccess(AccountChat(Owner), null, Secret));
        Assert.False(ChatService.CanAccess(AccountChat(Owner), Other, Secret));
        Assert.False(ChatService.CanAccess(AccountChat(Owner), null, null));
    }

    [Fact]
    public void A_conversation_of_a_guest_opens_with_its_secret_while_nobody_is_signed_in()
    {
        Assert.True(ChatService.CanAccess(GuestChat(), null, Secret));
        Assert.False(ChatService.CanAccess(GuestChat(), null, "wrong secret"));
        Assert.False(ChatService.CanAccess(GuestChat(), null, null));
        Assert.False(ChatService.CanAccess(GuestChat(), null, ""));
    }

    [Fact]
    public void A_conversation_of_a_guest_does_not_open_for_a_signed_in_customer()
    {
        // The bug: what was typed as a guest followed the shopper into their account's chat after signing in.
        Assert.False(ChatService.CanAccess(GuestChat(), Owner, Secret));
        Assert.False(ChatService.CanAccess(GuestChat(), Owner, null));
    }
}
