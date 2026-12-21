using Ecom.Api.Auth;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecom.Tests.Integration;

public sealed class SessionsTests : IAsyncLifetime
{
    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly SessionsService _sessions;
    private Guid _userId;

    public SessionsTests() =>
        _sessions = new SessionsService(_db, new JwtTokenService(new JwtSettings { Secret = new string('x', 40) }));

    public async Task InitializeAsync() =>
        _userId = await _db.UnscopedAsync(ctx =>
        {
            var user = new User { Email = $"sess-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.PlatformAdmin };
            ctx.Users.Add(user);
            return Task.FromResult(user.Id);
        });

    public Task DisposeAsync() =>
        _db.UnscopedAsync(async ctx =>
        {
            await ctx.Users.Where(u => u.Id == _userId).ExecuteDeleteAsync(); // cascades refresh tokens
            return true;
        });

    [IntegrationFact]
    public async Task Each_refresh_token_works_exactly_once()
    {
        var first = await _sessions.StartAsync(_userId, UserType.PlatformAdmin, null);
        var second = await _sessions.RefreshAsync(first.RefreshToken);
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.False(string.IsNullOrEmpty(second.AccessToken));
    }

    [IntegrationFact]
    public async Task Reusing_a_spent_token_fails_and_revokes_the_whole_family()
    {
        var first = await _sessions.StartAsync(_userId, UserType.PlatformAdmin, null);
        var second = await _sessions.RefreshAsync(first.RefreshToken);

        await Assert.ThrowsAsync<AppException>(() => _sessions.RefreshAsync(first.RefreshToken)); // reuse = theft signal
        await Assert.ThrowsAsync<AppException>(() => _sessions.RefreshAsync(second.RefreshToken)); // legitimate holder logged out too
    }

    [IntegrationFact]
    public async Task Unknown_tokens_are_rejected() =>
        await Assert.ThrowsAsync<AppException>(() => _sessions.RefreshAsync(new string('A', 43)));

    [IntegrationFact]
    public async Task Logout_revokes_the_family()
    {
        var first = await _sessions.StartAsync(_userId, UserType.PlatformAdmin, null);
        await _sessions.LogoutAsync(first.RefreshToken);
        await Assert.ThrowsAsync<AppException>(() => _sessions.RefreshAsync(first.RefreshToken));
    }

    [IntegrationFact]
    public async Task Concurrent_refreshes_with_the_same_token_let_at_most_one_succeed()
    {
        var first = await _sessions.StartAsync(_userId, UserType.PlatformAdmin, null);
        var attempts = await Task.WhenAll(
            Try(() => _sessions.RefreshAsync(first.RefreshToken)),
            Try(() => _sessions.RefreshAsync(first.RefreshToken)));
        Assert.True(attempts.Count(ok => ok) <= 1);
    }

    private static async Task<bool> Try(Func<Task<TokenPair>> action)
    {
        try { await action(); return true; }
        catch (Exception) { return false; }
    }
}
