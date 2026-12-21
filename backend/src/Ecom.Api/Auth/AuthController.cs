using Ecom.Api.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecom.Api.Auth;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly SessionsService _sessions;
    private readonly AccountService _account;

    public AuthController(AuthService auth, SessionsService sessions, AccountService account)
    {
        _auth = auth;
        _sessions = sessions;
        _account = account;
    }
    [AllowAnonymous, EnableRateLimiting("login")]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest dto, CancellationToken ct) =>
        Ok(await _auth.LoginAsync(dto, ct));

    [AllowAnonymous, EnableRateLimiting("refresh")]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(RefreshRequest dto, CancellationToken ct) =>
        Ok(await _sessions.RefreshAsync(dto.RefreshToken, ct));

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest dto, CancellationToken ct)
    {
        await _sessions.LogoutAsync(dto.RefreshToken, ct);
        return NoContent();
    }

    /// <summary>Always answers 204, whether or not the email is registered.</summary>
    [AllowAnonymous, EnableRateLimiting("forgot")]
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest dto, CancellationToken ct)
    {
        await _account.RequestResetAsync(dto.Email, null, ct);
        return NoContent();
    }

    [AllowAnonymous, EnableRateLimiting("forgot")]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest dto, CancellationToken ct)
    {
        await _account.ResetPasswordAsync(dto.Token, dto.Password, ct);
        return NoContent();
    }

    [AllowAnonymous, EnableRateLimiting("forgot")]
    [HttpPost("verify-email")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest dto, CancellationToken ct)
    {
        await _account.VerifyEmailAsync(dto.Token, ct);
        return NoContent();
    }

    /// <summary>Signed-in users choose a new password. Also the only call allowed while a temporary password is still in use.</summary>
    [EnableRateLimiting("forgot")]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest dto, CancellationToken ct)
    {
        var utype = Enum.TryParse<Ecom.Domain.UserType>(User.FindFirst("utype")?.Value, out var t) ? t : throw new AppException(401, "Invalid token");
        var pair = await _account.ChangePasswordAsync(User.UserId(), utype, User.TenantId(), dto, ct);
        return Ok(new { accessToken = pair.AccessToken, refreshToken = pair.RefreshToken });
    }

    /// <summary>For the signed-in user; sends a new verification link when the address is not verified yet.</summary>
    [EnableRateLimiting("forgot")]
    [HttpPost("resend-verification")]
    public async Task<IActionResult> ResendVerification(CancellationToken ct)
    {
        await _account.ResendVerificationAsync(User.UserId(), ct);
        return NoContent();
    }
}
