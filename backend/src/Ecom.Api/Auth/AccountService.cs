using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Auth;

public sealed class ForgotPasswordRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
}

public sealed class ResetPasswordRequest
{
    [Required, MinLength(20), MaxLength(200)] public string Token { get; init; } = "";
    [Required, MinLength(12), MaxLength(128)] public string Password { get; init; } = "";
}

public sealed class VerifyEmailRequest
{
    [Required, MinLength(20), MaxLength(200)] public string Token { get; init; } = "";
}

/// <summary>Password reset and email verification. Tokens are random, single use, hashed in the database and emailed as links.</summary>
public sealed class AccountService
{
    private const string InvalidToken = "This link is invalid or has expired";
    private static readonly TimeSpan ResetTtl = TimeSpan.FromHours(1);
    private static readonly TimeSpan VerifyTtl = TimeSpan.FromDays(3);
    /// <summary>At most one email per user and purpose per minute, so the endpoints cannot be used to flood a mailbox.</summary>
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

    private readonly ITenantDb _db;
    private readonly IPasswordService _passwords;
    private readonly IMailer _mailer;
    private readonly StoreResolver _stores;
    private readonly ILogger<AccountService> _log;
    private readonly string _appUrl;

    private readonly SessionsService _sessions;

    public AccountService(ITenantDb db, IPasswordService passwords, IMailer mailer, StoreResolver stores, IConfiguration config, ILogger<AccountService> log, SessionsService sessions)
    {
        _sessions = sessions;
        _db = db;
        _passwords = passwords;
        _mailer = mailer;
        _stores = stores;
        _log = log;
        _appUrl = (config["App:Url"] ?? "http://localhost:3000").TrimEnd('/');
    }

    // ---------------- password reset ----------------

    /// <summary>
    /// Always succeeds from the caller's point of view, so the endpoint cannot be used to find out which emails are registered.
    /// Staff and platform accounts reset from the back-office page; shoppers reset from their store page (storeSlug set).
    /// </summary>
    public async Task RequestResetAsync(string email, string? storeSlug, CancellationToken ct = default)
    {
        var e = email.Trim().ToLowerInvariant();
        Guid? tenantId = storeSlug is null ? null : await _stores.ResolveAsync(storeSlug, ct);

        var raw = await _db.InSystemAsync<string?>(async ctx =>
        {
            var user = await ctx.Users.FirstOrDefaultAsync(u => u.Email == e, ct);
            if (user is null) return null;
            // Shoppers have one account for the whole marketplace, so the shared page serves everyone.
            var allowed = tenantId is null
                ? true
                : user.UserType == UserType.Customer && await ctx.CustomerAccounts.AnyAsync(a => a.UserId == user.Id && a.TenantId == tenantId, ct);
            return allowed ? await IssueAsync(ctx, user.Id, UserTokenPurpose.PasswordReset, ResetTtl, ct) : null;
        }, ct);

        if (raw is null) return;
        var link = storeSlug is null ? $"{_appUrl}/reset-password?token={raw}" : $"{_appUrl}/s/{storeSlug}/reset-password?token={raw}";
        await SafeSendAsync(e, "Reset your password",
            $"We received a request to reset your password.\nChoose a new password here: {link}\nThis link works once and expires in 1 hour. If you did not ask for this, ignore this email.");
    }

    public async Task ResetPasswordAsync(string token, string newPassword, CancellationToken ct = default)
    {
        var hash = TokenUtil.Hash(token);
        var newHash = _passwords.Hash(newPassword);
        await _db.InSystemAsync<int>(async ctx =>
        {
            var row = await ctx.UserTokens.FirstOrDefaultAsync(t => t.TokenHash == hash && t.Purpose == UserTokenPurpose.PasswordReset, ct);
            if (row is null || row.UsedAt != null || row.ExpiresAt < DateTime.UtcNow) throw new AppException(400, InvalidToken);

            // Atomic claim: two concurrent requests with the same link cannot both succeed.
            DateTime? now = DateTime.UtcNow;
            var claimed = await ctx.UserTokens.Where(t => t.Id == row.Id && t.UsedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
            if (claimed == 0) throw new AppException(400, InvalidToken);

            var user = await ctx.Users.FirstAsync(u => u.Id == row.UserId, ct);
            user.PasswordHash = newHash;
            user.EmailVerifiedAt ??= DateTime.UtcNow; // the reset email reached the mailbox owner
            // Everyone signed in with the old password is signed out: all refresh-token families are revoked.
            await ctx.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
            ctx.AuditLogs.Add(AuditLog.Create(null, user.Id, "auth.password_reset", new { user.Id }));
            return 1;
        }, ct);
    }

    // ---------------- email verification ----------------

    /// <summary>Sends a verification link to an account that is not verified yet. Silent when the email is unknown or already verified.</summary>
    public async Task SendVerificationByEmailAsync(string email, CancellationToken ct = default)
    {
        var e = email.Trim().ToLowerInvariant();
        var raw = await _db.InSystemAsync<string?>(async ctx =>
        {
            var user = await ctx.Users.FirstOrDefaultAsync(u => u.Email == e, ct);
            return user is null || user.EmailVerifiedAt != null ? null : await IssueAsync(ctx, user.Id, UserTokenPurpose.EmailVerify, VerifyTtl, ct);
        }, ct);
        if (raw is not null) await SendVerificationMailAsync(e, raw);
    }

    /// <summary>For the signed-in user ("resend"). Silent when the address is already verified or a link was just sent.</summary>
    public async Task ResendVerificationAsync(Guid userId, CancellationToken ct = default)
    {
        var sent = await _db.InSystemAsync<(string Email, string Token)?>(async ctx =>
        {
            var user = await ctx.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null || user.EmailVerifiedAt != null) return null;
            var raw = await IssueAsync(ctx, user.Id, UserTokenPurpose.EmailVerify, VerifyTtl, ct);
            return raw is null ? null : (user.Email, raw);
        }, ct);
        if (sent is { } s) await SendVerificationMailAsync(s.Email, s.Token);
    }

    /// <summary>Used right after registration: the account exists already, so a failure here must never fail the registration.</summary>
    public async Task TrySendVerificationAsync(string email, CancellationToken ct = default)
    {
        try { await SendVerificationByEmailAsync(email, ct); }
        catch (Exception ex) { _log.LogError(ex, "Could not queue the verification email"); }
    }

    public async Task VerifyEmailAsync(string token, CancellationToken ct = default)
    {
        var hash = TokenUtil.Hash(token);
        await _db.InSystemAsync<int>(async ctx =>
        {
            var row = await ctx.UserTokens.FirstOrDefaultAsync(t => t.TokenHash == hash && t.Purpose == UserTokenPurpose.EmailVerify, ct);
            if (row is null || row.UsedAt != null || row.ExpiresAt < DateTime.UtcNow) throw new AppException(400, InvalidToken);
            DateTime? now = DateTime.UtcNow;
            var claimed = await ctx.UserTokens.Where(t => t.Id == row.Id && t.UsedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
            if (claimed == 0) throw new AppException(400, InvalidToken);
            await ctx.Users.Where(u => u.Id == row.UserId && u.EmailVerifiedAt == null).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailVerifiedAt, now), ct);
            return 1;
        }, ct);
    }

    // ---------------- helpers ----------------

    /// <summary>Creates a token unless one was issued within the cooldown (returns null then). Older unused tokens stop working.</summary>
    private static async Task<string?> IssueAsync(EcomDbContext ctx, Guid userId, UserTokenPurpose purpose, TimeSpan ttl, CancellationToken ct)
    {
        var since = DateTime.UtcNow - Cooldown;
        if (await ctx.UserTokens.AnyAsync(t => t.UserId == userId && t.Purpose == purpose && t.CreatedAt > since, ct)) return null;
        DateTime? now = DateTime.UtcNow;
        await ctx.UserTokens.Where(t => t.UserId == userId && t.Purpose == purpose && t.UsedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        var (token, hash) = TokenUtil.Generate();
        ctx.UserTokens.Add(new UserToken { UserId = userId, Purpose = purpose, TokenHash = hash, ExpiresAt = DateTime.UtcNow.Add(ttl) });
        return token;
    }

    private Task SendVerificationMailAsync(string email, string raw) =>
        SafeSendAsync(email, "Confirm your email address",
            $"Confirm your email address: {_appUrl}/verify-email?token={raw}\nThis link works once and expires in 3 days.");

    /// <summary>A mail outage must not turn into an error that reveals whether an account exists, so failures are only logged.</summary>
    private async Task SafeSendAsync(string to, string subject, string body)
    {
        try { await _mailer.SendAsync(to, subject, body); }
        catch (Exception ex) { _log.LogError(ex, "Could not send \"{Subject}\" email", subject); }
    }

    /// <summary>
    /// The signed-in user picks a new password (required for accounts created with a temporary password).
    /// Every other session is signed out and a fresh session is returned.
    /// </summary>
    public async Task<TokenPair> ChangePasswordAsync(Guid userId, UserType userType, Guid? tenantId, ChangePasswordRequest dto, CancellationToken ct = default)
    {
        await _db.InSystemAsync(async ctx =>
        {
            var user = await ctx.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new AppException(401, "Invalid token");
            if (!_passwords.Verify(user.PasswordHash, dto.CurrentPassword)) throw new AppException(400, "The current password is not correct");
            if (dto.CurrentPassword == dto.NewPassword) throw new AppException(400, "Choose a password you have not used before");
            user.PasswordHash = _passwords.Hash(dto.NewPassword);
            user.MustChangePassword = false;
            DateTime? now = DateTime.UtcNow;
            await ctx.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, userId, "auth.password_changed"));
            return true;
        }, ct);
        return await _sessions.StartAsync(userId, userType, tenantId, ct);
    }
}
