using Ecom.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Health;

[ApiController]
[Route("api/health")]
public sealed class HealthController : ControllerBase
{
    private readonly ITenantDb _db;

    public HealthController(ITenantDb db) => _db = db;

    /// <summary>Liveness: the process is up. No database call, so a DB outage does not make the orchestrator restart the API.</summary>
    [AllowAnonymous]
    [HttpGet("live")]
    public IActionResult Live() => Ok(new { status = "live" });

    /// <summary>Readiness: the database answers.</summary>
    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> Check(CancellationToken ct)
    {
        var ok = await _db.UnscopedAsync(ctx => ctx.Database.CanConnectAsync(ct), ct);
        return ok ? Ok(new { status = "ok", time = DateTime.UtcNow }) : StatusCode(503, new { status = "database unavailable" });
    }
}
