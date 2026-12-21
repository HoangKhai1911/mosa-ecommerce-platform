using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Orders;

/// <summary>
/// Releases stock held by orders whose reservation lapsed (unpaid online orders, unconfirmed COD orders).
/// Each order is cancelled in its own transaction, so one bad order never blocks the rest.
/// </summary>
public sealed class ReservationExpiryService : BackgroundService
{
    private readonly ITenantDb _db;
    private readonly ILogger<ReservationExpiryService> _log;

    public ReservationExpiryService(ITenantDb db, ILogger<ReservationExpiryService> log)
    {
        _db = db;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { _log.LogError(e, "Reservation expiry sweep failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Public so integration tests can trigger a sweep. Returns the number of orders expired.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var overdue = await _db.InSystemAsync(ctx => ctx.Orders
            .Where(o => o.Status == OrderStatus.Pending && o.ReservedUntil != null && o.ReservedUntil < now)
            .OrderBy(o => o.ReservedUntil).Take(200)
            .Select(o => new { o.Id, o.TenantId }).ToListAsync(ct), ct);

        var expired = 0;
        foreach (var o in overdue)
        {
            try
            {
                await _db.InTenantAsync(o.TenantId, async ctx =>
                {
                    await OrderWorkflow.TransitionAsync(ctx, o.TenantId, o.Id, OrderStatus.Cancelled, null, ct);
                    return true;
                }, ct);
                expired++;
            }
            catch (Exception e) when (e is Common.AppException or DbUpdateException)
            {
                // Someone paid/cancelled it in the meantime; nothing to do.
                _log.LogInformation("Order {OrderId} no longer expirable: {Reason}", o.Id, e.Message);
            }
        }
        return expired;
    }
}
