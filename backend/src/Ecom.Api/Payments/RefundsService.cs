using Ecom.Api.Common;
using Ecom.Api.Orders;
using Ecom.Api.Payments.Gateways;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Payments;

/// <summary>
/// Refund workflow: request (refund.request) -> approve by a DIFFERENT person (refund.approve) -> execute (refund.execute).
/// Money is "reserved" on the payment (refunded_vnd) before the gateway is called and released if the gateway refuses,
/// so concurrent executions can never refund more than was paid. A gateway answer we cannot interpret leaves the refund in
/// Processing for a human to resolve; we never guess about money.
/// </summary>
public sealed class RefundsService
{
    private sealed record StartInfo(Refund Refund, Payment Payment, GatewayCredentials Creds, bool IsFull);

    private readonly ITenantDb _db;
    private readonly PaymentsService _payments;
    private readonly IGatewayRegistry _gateways;

    public RefundsService(ITenantDb db, PaymentsService payments, IGatewayRegistry gateways)
    {
        _db = db;
        _payments = payments;
        _gateways = gateways;
    }

    public Task<RefundDto> RequestAsync(Guid tenantId, Guid actor, CreateRefundRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var payment = await ctx.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == dto.PaymentId, ct)
                          ?? throw new AppException(404, "Payment not found");
            if (payment.Status != PaymentStatus.Succeeded) throw new AppException(409, "Only successful payments can be refunded");
            var orderStatus = await ctx.Orders.Where(o => o.Id == payment.OrderId).Select(o => o.Status).FirstAsync(ct);
            if (!RefundRules.OrderAllowsRefund(orderStatus))
                throw new AppException(409, $"An order that is {orderStatus} cannot be refunded yet (cancel or deliver it first)");

            var open = await ctx.Refunds.Where(r => r.PaymentId == payment.Id &&
                    (r.Status == RefundStatus.Requested || r.Status == RefundStatus.Approved))
                .SumAsync(r => (long?)r.AmountVnd, ct) ?? 0;
            var available = payment.AmountVnd - payment.RefundedVnd - open;
            if (dto.AmountVnd > available)
                throw new AppException(400, $"At most {available:N0} VND can still be refunded for this payment");

            var refund = new Refund
            {
                TenantId = tenantId, PaymentId = payment.Id, OrderId = payment.OrderId,
                AmountVnd = dto.AmountVnd, Reason = dto.Reason.Trim(), RequestedBy = actor,
            };
            ctx.Refunds.Add(refund);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "refund.requested", new { refund.Id, refund.AmountVnd }));
            return ToDto(refund);
        }, ct);

    public Task<RefundDto> ReviewAsync(Guid tenantId, Guid actor, Guid id, bool approve, string? note, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var refund = await ctx.Refunds.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new AppException(404, "Refund not found");
            if (approve && !RefundRules.CanApprove(refund.RequestedBy, actor))
                throw new AppException(403, "You cannot approve a refund you requested yourself");

            var to = approve ? RefundStatus.Approved : RefundStatus.Rejected;
            var now = DateTime.UtcNow;
            var claimed = await ctx.Refunds.Where(r => r.Id == id && r.Status == RefundStatus.Requested)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, to).SetProperty(r => r.ReviewedBy, (Guid?)actor)
                    .SetProperty(r => r.ReviewedAt, (DateTime?)now).SetProperty(r => r.ReviewNote, note), ct);
            if (claimed == 0) throw new AppException(409, "This refund was already reviewed");
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, approve ? "refund.approved" : "refund.rejected", new { id }));
            return ToDto(await ctx.Refunds.AsNoTracking().FirstAsync(r => r.Id == id, ct));
        }, ct);

    public async Task<RefundDto> ExecuteAsync(Guid tenantId, Guid actor, Guid id, string clientIp, CancellationToken ct)
    {
        // Step 1 (transaction): claim the refund and reserve the money on the payment.
        var start = await _db.InTenantAsync<StartInfo?>(tenantId, async ctx =>
        {
            var refund = await ctx.Refunds.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new AppException(404, "Refund not found");
            if (refund.Status is not (RefundStatus.Approved or RefundStatus.Failed))
                throw new AppException(409, $"A refund that is {refund.Status} cannot be executed");

            var claimed = await ctx.Refunds.Where(r => r.Id == id && (r.Status == RefundStatus.Approved || r.Status == RefundStatus.Failed))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RefundStatus.Processing).SetProperty(r => r.ErrorMessage, (string?)null), ct);
            if (claimed == 0) throw new AppException(409, "This refund is already being executed");

            var payment = await ctx.Payments.AsNoTracking().FirstAsync(p => p.Id == refund.PaymentId, ct);
            var isFull = payment.RefundedVnd == 0 && refund.AmountVnd == payment.AmountVnd;
            var amount = refund.AmountVnd;
            var reserved = await ctx.Payments.Where(p => p.Id == payment.Id && p.RefundedVnd + amount <= p.AmountVnd)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.RefundedVnd, p => p.RefundedVnd + amount), ct);
            if (reserved == 0)
            {
                await ctx.Refunds.Where(r => r.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.Status, RefundStatus.Failed).SetProperty(r => r.ErrorMessage, "Exceeds the amount still refundable"), ct);
                return null;
            }

            var cfg = await ctx.PaymentGatewayConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.Provider == payment.Provider, ct);
            if (cfg is null)
            {
                await ReleaseAsync(ctx, payment.Id, amount, ct);
                await ctx.Refunds.Where(r => r.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.Status, RefundStatus.Failed).SetProperty(r => r.ErrorMessage, "Payment gateway is not configured"), ct);
                return null;
            }
            return new StartInfo(refund, payment, _payments.Decrypt(cfg), isFull);
        }, ct);

        if (start is null) return await GetAsync(tenantId, id, ct);

        // Step 2 (no transaction held open): call the gateway.
        var result = await _gateways.Get(start.Payment.Provider).RefundAsync(start.Creds, new RefundCall(
            RefundRef: id.ToString("N"), TxnRef: start.Payment.TxnRef, AmountVnd: start.Refund.AmountVnd, IsFullRefund: start.IsFull,
            ProviderTransactionId: start.Payment.ProviderTransactionId, PaymentCreatedAtUtc: start.Payment.CreatedAt,
            RequestedBy: actor.ToString("N"), Reason: start.Refund.Reason, ClientIp: clientIp), ct);

        // Step 3 (transaction): record what really happened.
        return await _db.InTenantAsync(tenantId, async ctx =>
        {
            if (result.Success) await CompleteAsync(ctx, tenantId, actor, start.Refund, start.Payment, result.ProviderRefundId, ct);
            else if (result.Pending)
                await ctx.Refunds.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.ErrorMessage,
                    $"Outcome unknown ({result.Code}): check the gateway portal, then call /resolve. {result.Message}"), ct);
            else
            {
                await ReleaseAsync(ctx, start.Payment.Id, start.Refund.AmountVnd, ct);
                await ctx.Refunds.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RefundStatus.Failed)
                    .SetProperty(r => r.ErrorMessage, $"Gateway refused ({result.Code}): {result.Message}"), ct);
            }
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "refund.executed", new { id, result.Success, result.Pending, result.Code }));
            return ToDto(await ctx.Refunds.AsNoTracking().FirstAsync(r => r.Id == id, ct));
        }, ct);
    }

    /// <summary>A human checked the gateway portal and tells us how a Processing refund really ended.</summary>
    public Task<RefundDto> ResolveAsync(Guid tenantId, Guid actor, Guid id, bool succeeded, string? note, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var refund = await ctx.Refunds.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new AppException(404, "Refund not found");
            if (refund.Status != RefundStatus.Processing) throw new AppException(409, "Only refunds in Processing can be resolved by hand");
            var payment = await ctx.Payments.AsNoTracking().FirstAsync(p => p.Id == refund.PaymentId, ct);

            if (succeeded) await CompleteAsync(ctx, tenantId, actor, refund, payment, null, ct);
            else
            {
                var claimed = await ctx.Refunds.Where(r => r.Id == id && r.Status == RefundStatus.Processing)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RefundStatus.Failed).SetProperty(r => r.ErrorMessage, note ?? "Confirmed as not refunded"), ct);
                if (claimed == 0) throw new AppException(409, "The refund changed meanwhile");
                await ReleaseAsync(ctx, payment.Id, refund.AmountVnd, ct);
            }
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "refund.resolved", new { id, succeeded }));
            return ToDto(await ctx.Refunds.AsNoTracking().FirstAsync(r => r.Id == id, ct));
        }, ct);

    public Task<PageResult<RefundDto>> ListAsync(Guid tenantId, RefundStatus? status, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var q = ctx.Refunds.AsNoTracking().Where(r => r.TenantId == tenantId);
            if (status is { } st) q = q.Where(r => r.Status == st);
            var total = await q.CountAsync(ct);
            var items = await q.OrderByDescending(r => r.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
            return new PageResult<RefundDto>(items.Select(ToDto).ToList(), p, size, total);
        }, ct);
    }

    public Task<RefundDto> GetAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx => ToDto(await ctx.Refunds.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new AppException(404, "Refund not found")), ct);

    // ---- internals ----

    private static async Task CompleteAsync(EcomDbContext ctx, Guid tenantId, Guid actor, Refund refund, Payment payment, string? providerRefundId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var claimed = await ctx.Refunds.Where(r => r.Id == refund.Id && r.Status == RefundStatus.Processing)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RefundStatus.Succeeded).SetProperty(r => r.ProviderRefundId, providerRefundId)
                .SetProperty(r => r.CompletedAt, (DateTime?)now).SetProperty(r => r.ErrorMessage, (string?)null), ct);
        if (claimed == 0) throw new AppException(409, "The refund changed meanwhile");

        ctx.LedgerEntries.Add(new LedgerEntry
        {
            TenantId = tenantId, Kind = LedgerKind.Refund, AmountVnd = -refund.AmountVnd, PaymentId = payment.Id,
            RefundId = refund.Id, OrderId = refund.OrderId, Provider = payment.Provider,
        });

        // Everything paid has been given back: the order becomes Refunded (releasing any stock it still holds).
        var refundedNow = await ctx.Payments.Where(p => p.Id == payment.Id).Select(p => p.RefundedVnd).FirstAsync(ct);
        if (refundedNow == payment.AmountVnd)
        {
            var status = await ctx.Orders.Where(o => o.Id == refund.OrderId).Select(o => o.Status).FirstAsync(ct);
            if (status is OrderStatus.Paid or OrderStatus.Delivered)
            {
                // The money is already back with the customer; a failed status change must not undo that fact.
                try { await OrderWorkflow.TransitionAsync(ctx, tenantId, refund.OrderId, OrderStatus.Refunded, actor, ct); }
                catch (AppException e)
                {
                    await ctx.Refunds.Where(r => r.Id == refund.Id)
                        .ExecuteUpdateAsync(s => s.SetProperty(r => r.ErrorMessage, $"Refunded, but the order status was not updated: {e.Message}"), ct);
                }
            }
        }
    }

    private static Task<int> ReleaseAsync(EcomDbContext ctx, Guid paymentId, long amount, CancellationToken ct) =>
        ctx.Payments.Where(p => p.Id == paymentId && p.RefundedVnd >= amount)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.RefundedVnd, p => p.RefundedVnd - amount), ct);

    private static RefundDto ToDto(Refund r) => new(r.Id, r.PaymentId, r.OrderId, r.AmountVnd, r.Reason, r.Status, r.RequestedBy,
        r.ReviewedBy, r.ReviewNote, r.ProviderRefundId, r.ErrorMessage, r.CreatedAt, r.CompletedAt);
}
