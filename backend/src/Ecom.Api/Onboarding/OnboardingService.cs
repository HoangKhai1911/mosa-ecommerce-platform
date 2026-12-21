using System.ComponentModel.DataAnnotations;
using Ecom.Api.Auth;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Onboarding;

public sealed class StartOnboardingRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
}

public sealed class TokenRequest
{
    [Required, MinLength(20), MaxLength(200)] public string Token { get; init; } = "";
}

public sealed class CompleteOnboardingRequest
{
    [Required, MinLength(20), MaxLength(200)] public string Token { get; init; } = "";
    [Required, MinLength(12), MaxLength(128)] public string Password { get; init; } = "";
    [RegularExpression(@"^(\+84|0)\d{9,10}$", ErrorMessage = "Invalid phone number")] public string? Phone { get; init; }
    public BusinessType BusinessType { get; init; }
    [Required, MinLength(2), MaxLength(200)] public string LegalName { get; init; } = "";
    [MaxLength(100)] public string? BrandName { get; init; }
    [Required, RegularExpression(@"^\d{10}(-\d{3})?$", ErrorMessage = "Invalid tax code")] public string TaxCode { get; init; } = "";
    [Required, RegularExpression(@"^[a-z0-9][a-z0-9-]{1,28}[a-z0-9]$", ErrorMessage = "Slug: 3-30 chars of a-z, 0-9 and hyphens")]
    public string Slug { get; init; } = "";
}

/// <summary>
/// Business onboarding without admin approval: a business leaves its email, we mail a single-use link
/// (which also proves the address is theirs), and the link opens the registration form. The store opens at once.
/// </summary>
public sealed class OnboardingService
{
    private const string InvalidLink = "This link is invalid or has expired";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(48);
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

    private readonly ITenantDb _db;
    private readonly IMailer _mailer;
    private readonly AuthService _auth;
    private readonly ILogger<OnboardingService> _log;
    private readonly string _businessUrl;

    public OnboardingService(ITenantDb db, IMailer mailer, AuthService auth, IConfiguration config, ILogger<OnboardingService> log)
    {
        _db = db; _mailer = mailer; _auth = auth; _log = log;
        _businessUrl = (config["Business:Url"] ?? config["App:Url"] ?? "http://localhost:3000").TrimEnd('/');
    }

    /// <summary>Always succeeds for the caller, so the endpoint cannot reveal which emails already have an account.</summary>
    public async Task StartAsync(string email, CancellationToken ct = default)
    {
        email = email.Trim().ToLowerInvariant();
        var mail = await _db.InSystemAsync<(string Subject, string Body)?>(async ctx =>
        {
            if (await ctx.Users.AnyAsync(u => u.Email == email, ct))
                return ("You already have an account", $"This email address already has an account. Sign in here: {_businessUrl}/business/login");
            var since = DateTime.UtcNow - Cooldown;
            if (await ctx.RegistrationInvites.AnyAsync(i => i.Email == email && i.CreatedAt > since, ct)) return null;
            DateTime? now = DateTime.UtcNow;
            await ctx.RegistrationInvites.Where(i => i.Email == email && i.UsedAt == null).ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedAt, now), ct);
            var (token, hash) = TokenUtil.Generate();
            ctx.RegistrationInvites.Add(new RegistrationInvite { Email = email, TokenHash = hash, ExpiresAt = DateTime.UtcNow.Add(Ttl) });
            return ("Finish opening your store",
                $"Your email address is confirmed. Continue your store registration here: {_businessUrl}/business/register?token={token}\nThis link works once and expires in 48 hours.");
        }, ct);
        if (mail is { } m)
        {
            try { await _mailer.SendAsync(email, m.Subject, m.Body); }
            catch (Exception ex) { _log.LogError(ex, "Could not send onboarding email"); }
        }
    }

    /// <summary>Lets the registration form show which email the link was sent to.</summary>
    public Task<string> CheckAsync(string token, CancellationToken ct = default) =>
        _db.InSystemAsync(async ctx => (await FindAsync(ctx, token, ct)).Email, ct);

    public async Task<object> CompleteAsync(CompleteOnboardingRequest dto, CancellationToken ct = default)
    {
        var (id, email) = await _db.InSystemAsync(async ctx =>
        {
            var i = await FindAsync(ctx, dto.Token, ct);
            return (i.Id, i.Email);
        }, ct);

        var result = await _auth.RegisterVerifiedTenantAsync(new RegisterTenantRequest
        {
            Email = email, Password = dto.Password, Phone = dto.Phone, BusinessType = dto.BusinessType,
            LegalName = dto.LegalName, BrandName = dto.BrandName, TaxCode = dto.TaxCode, Slug = dto.Slug,
        }, ct);

        await _db.InSystemAsync(async ctx =>
        {
            DateTime? now = DateTime.UtcNow;
            await ctx.RegistrationInvites.Where(i => i.Id == id).ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedAt, now), ct);
            return 1;
        }, ct);
        return result;
    }

    private static async Task<RegistrationInvite> FindAsync(EcomDbContext ctx, string token, CancellationToken ct)
    {
        var hash = TokenUtil.Hash(token);
        var i = await ctx.RegistrationInvites.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (i is null || i.UsedAt != null || i.ExpiresAt < DateTime.UtcNow) throw new AppException(400, InvalidLink);
        return i;
    }
}

[ApiController, Route("api/business"), AllowAnonymous]
public sealed class OnboardingController : ControllerBase
{
    private readonly OnboardingService _svc;
    public OnboardingController(OnboardingService svc) => _svc = svc;

    [HttpPost("start"), EnableRateLimiting("register")]
    public async Task<IActionResult> Start(StartOnboardingRequest dto, CancellationToken ct)
    {
        await _svc.StartAsync(dto.Email, ct);
        return NoContent();
    }

    [HttpPost("invite/check"), EnableRateLimiting("forgot")]
    public async Task<IActionResult> Check(TokenRequest dto, CancellationToken ct) => Ok(new { email = await _svc.CheckAsync(dto.Token, ct) });

    [HttpPost("register"), EnableRateLimiting("register")]
    public async Task<IActionResult> Register(CompleteOnboardingRequest dto, CancellationToken ct) => Ok(await _svc.CompleteAsync(dto, ct));
}
