using System.Text.Json;
using Ecom.Api.Common;
using Ecom.Api.Orders;
using Ecom.Api.Payments.Gateways;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Ecom.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ecom.Api.Payments;

public sealed class PaymentsService
{
    private sealed record Secrets(string? AccessKey, string SecretKey);

    private readonly ITenantDb _db;
    private readonly ISecretProtector _protector;
    private readonly IGatewayRegistry _gateways;
    private readonly PaymentsOptions _opt;

    public PaymentsService(ITenantDb db, ISecretProtector protector, IGatewayRegistry gateways, IOptions<PaymentsOptions> opt)
    {
        _db = db;
        _protector = protector;
        _gateways = gateways;
        _opt = opt.Value;
    }

    // ---------------- gateway configuration (staff, payment.config) ----------------

    public Task<List<GatewayConfigDto>> ListConfigsAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, ctx => ctx.PaymentGatewayConfigs.AsNoTracking().OrderBy(c => c.Provider)
            .Select(c => new GatewayConfigDto(c.Provider, c.MerchantCode, c.IsSandbox, c.IsActive, c.CredentialsEnc != "", c.UpdatedAt)).ToListAsync(ct), ct);

    public async Task<GatewayConfigDto> SaveConfigAsync(Guid tenantId, Guid actor, PaymentProvider provider, SaveGatewayRequest dto, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await _db.InTenantAsync(tenantId, async ctx =>
                {
                    var cfg = await ctx.PaymentGatewayConfigs.FirstOrDefaultAsync(c => c.Provider == provider, ct);
                    var old = cfg is null ? null : JsonSerializer.Deserialize<Secrets>(_protector.Unprotect(cfg.CredentialsEnc));

                    var secret = string.IsNullOrWhiteSpace(dto.SecretKey) ? old?.SecretKey : dto.SecretKey.Trim();
                    var access = string.IsNullOrWhiteSpace(dto.AccessKey) ? old?.AccessKey : dto.AccessKey.Trim();
                    if (string.IsNullOrEmpty(secret)) throw new AppException(400, "SecretKey is required");
                    if (provider == PaymentProvider.MoMo && string.IsNullOrEmpty(access)) throw new AppException(400, "AccessKey is required for MoMo");

                    var enc = _protector.Protect(JsonSerializer.Serialize(new Secrets(access, secret)));
                    if (cfg is null)
                    {
                        cfg = new PaymentGatewayConfig { TenantId = tenantId, Provider = provider };
                        ctx.PaymentGatewayConfigs.Add(cfg);
                    }
                    cfg.MerchantCode = dto.MerchantCode.Trim();
                    cfg.CredentialsEnc = enc;
                    cfg.IsSandbox = dto.IsSandbox;
                    cfg.IsActive = dto.IsActive;
                    cfg.UpdatedAt = DateTime.UtcNow;
                    // Never log the secrets: only that the configuration changed.
                    ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "payment.gateway_configured",
                        new { provider = provider.ToString(), cfg.IsActive, cfg.IsSandbox }));
                    return new GatewayConfigDto(cfg.Provider, cfg.MerchantCode, cfg.IsSandbox, cfg.IsActive, true, cfg.UpdatedAt);
                }, ct);
            }
            catch (DbUpdateException e) when (attempt == 0 && SqlErrors.IsUniqueViolation(e)) { }
        }
    }

    /// <summary>Public: which payment methods a store accepts right now.</summary>
    public static Task<List<PaymentProvider>> ActiveProvidersAsync(EcomDbContext ctx, CancellationToken ct) =>
        ctx.PaymentGatewayConfigs.AsNoTracking().Where(c => c.IsActive).Select(c => c.Provider).ToListAsync(ct);

    // ---------------- customer starts paying ----------------

    public async Task<StartPaymentResult> StartAsync(Guid tenantId, Guid userId, Guid orderId, PaymentProvider provider, string clientIp, CancellationToken ct)
    {
        var (payment, creds, orderNumber, expiresAt) = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var order = await ctx.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId && o.CustomerAccountId == account, ct)
                        ?? throw new AppException(404, "Order not found");
            if (order.PaymentMethod != PaymentMethod.Online) throw new AppException(409, "This order is cash on delivery");
            if (order.Status != OrderStatus.Pending) throw new AppException(409, $"The order is already {order.Status}");
            if (order.ReservedUntil is not { } until || until <= DateTime.UtcNow) throw new AppException(409, "The payment window of this order has expired");

            var cfg = await ctx.PaymentGatewayConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.Provider == provider && c.IsActive, ct)
                      ?? throw new AppException(400, $"{provider} is not available in this store");

            var p = new Payment { TenantId = tenantId, OrderId = order.Id, Provider = provider, AmountVnd = order.TotalVnd };
            p.TxnRef = p.Id.ToString("N");
            ctx.Payments.Add(p);
            return (p, Decrypt(cfg), order.Number, until);
        }, ct);

        try
        {
            var result = await _gateways.Get(provider).CreatePaymentAsync(creds, new CreatePaymentRequest(
                payment.TxnRef, payment.AmountVnd, $"Thanh toan don hang {orderNumber}",
                ReturnUrl(provider, tenantId), IpnUrl(provider, tenantId), clientIp, payment.CreatedAt, expiresAt), ct);
            return new StartPaymentResult(payment.Id, result.RedirectUrl);
        }
        catch
        {
            await _db.InTenantAsync(tenantId, async ctx =>
            {
                await ctx.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Failed).SetProperty(p => p.Note, "Could not create the gateway session"), CancellationToken.None);
                return true;
            }, CancellationToken.None);
            throw;
        }
    }

    // ---------------- gateway callbacks (anonymous endpoints; authenticity = signature) ----------------

    /// <summary>
    /// Idempotent. Called for both the server-to-server IPN and the browser return, in any order, any number of times.
    /// The tenant id comes from the callback URL (untrusted): it only selects whose secret verifies the signature,
    /// and every lookup stays inside that tenant's Row-Level Security scope.
    /// </summary>
    public async Task<CallbackOutcome> HandleCallbackAsync(Guid tenantId, PaymentProvider provider, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        var creds = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var cfg = await ctx.PaymentGatewayConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.Provider == provider, ct);
            return cfg is null ? null : Decrypt(cfg);
        }, ct);
        if (creds is null) return new CallbackOutcome(CallbackOutcomeKind.NotFound, null, false);

        var r = _gateways.Get(provider).VerifyCallback(creds, fields);
        if (!r.SignatureValid) return new CallbackOutcome(CallbackOutcomeKind.InvalidSignature, null, false);

        return await _db.InTenantAsync(tenantId, async ctx =>
        {
            var payment = await ctx.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.TxnRef == r.TxnRef && p.Provider == provider, ct);
            if (payment is null) return new CallbackOutcome(CallbackOutcomeKind.NotFound, null, false);
            var orderNumber = await ctx.Orders.Where(o => o.Id == payment.OrderId).Select(o => o.Number).FirstAsync(ct);

            if (payment.Status != PaymentStatus.Pending)
                return new CallbackOutcome(CallbackOutcomeKind.AlreadyProcessed, orderNumber, payment.Status == PaymentStatus.Succeeded);

            if (r.AmountVnd != payment.AmountVnd)
            {
                await ctx.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.NeedsAttention, true)
                        .SetProperty(p => p.Note, $"Callback amount {r.AmountVnd} differs from expected {payment.AmountVnd}"), ct);
                return new CallbackOutcome(CallbackOutcomeKind.AmountMismatch, orderNumber, false);
            }

            if (!r.Success)
            {
                await ctx.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Failed).SetProperty(p => p.ProviderCode, r.Code), ct);
                return new CallbackOutcome(CallbackOutcomeKind.Ok, orderNumber, false);
            }

            // Atomic claim: if the IPN and the browser return race, exactly one proceeds.
            var now = DateTime.UtcNow;
            var claimed = await ctx.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Succeeded)
                    .SetProperty(p => p.ProviderTransactionId, r.ProviderTransactionId)
                    .SetProperty(p => p.ProviderPayDate, r.PayDate)
                    .SetProperty(p => p.ProviderCode, r.Code)
                    .SetProperty(p => p.PaidAt, (DateTime?)now), ct);
            if (claimed == 0) return new CallbackOutcome(CallbackOutcomeKind.AlreadyProcessed, orderNumber, true);

            ctx.LedgerEntries.Add(new LedgerEntry
            {
                TenantId = tenantId, Kind = LedgerKind.Payment, AmountVnd = payment.AmountVnd,
                PaymentId = payment.Id, OrderId = payment.OrderId, Provider = provider,
            });

            string? problem = null;
            var status = await ctx.Orders.Where(o => o.Id == payment.OrderId).Select(o => o.Status).FirstAsync(ct);
            if (status == OrderStatus.Pending)
            {
                try { await OrderWorkflow.TransitionAsync(ctx, tenantId, payment.OrderId, OrderStatus.Paid, null, ct); }
                catch (AppException e) { problem = e.Message; }
            }
            else problem = $"The order was already {status} when the payment arrived";

            if (problem is not null)
                await ctx.Payments.Where(p => p.Id == payment.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.NeedsAttention, true).SetProperty(p => p.Note, problem), ct);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, null, "payment.succeeded", new { paymentId = payment.Id, payment.OrderId, provider = provider.ToString(), needsAttention = problem is not null }));
            return new CallbackOutcome(CallbackOutcomeKind.Ok, orderNumber, true);
        }, ct);
    }

    // ---------------- staff views ----------------

    public Task<PageResult<PaymentDto>> ListAsync(Guid tenantId, PaymentStatus? status, bool? needsAttention, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var q = ctx.Payments.AsNoTracking().Where(x => x.TenantId == tenantId);
            if (status is { } st) q = q.Where(x => x.Status == st);
            if (needsAttention is { } na) q = q.Where(x => x.NeedsAttention == na);
            var total = await q.CountAsync(ct);
            var items = await q.OrderByDescending(x => x.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
            return new PageResult<PaymentDto>(items.Select(ToDto).ToList(), p, size, total);
        }, ct);
    }

    public Task<PaymentDto> GetAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx => ToDto(await ctx.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AppException(404, "Payment not found")), ct);

    public Task<LedgerSummary> LedgerAsync(Guid tenantId, DateTime? from, DateTime? to, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var q = ctx.LedgerEntries.AsNoTracking().Where(l => l.TenantId == tenantId);
            if (from is { } f) q = q.Where(l => l.CreatedAt >= f.ToUniversalTime());
            if (to is { } t) q = q.Where(l => l.CreatedAt < t.ToUniversalTime());
            var rows = await q.GroupBy(l => new { l.Provider, l.Kind }).Select(g => new { g.Key.Provider, g.Key.Kind, Sum = g.Sum(x => x.AmountVnd) }).ToListAsync(ct);
            var byProvider = rows.GroupBy(r => r.Provider).Select(g => new LedgerByProvider(g.Key,
                g.Where(x => x.Kind == LedgerKind.Payment).Sum(x => x.Sum), -g.Where(x => x.Kind == LedgerKind.Refund).Sum(x => x.Sum))).ToList();
            var received = byProvider.Sum(x => x.ReceivedVnd);
            var refunded = byProvider.Sum(x => x.RefundedVnd);
            return new LedgerSummary(received, refunded, received - refunded, byProvider);
        }, ct);

    public Task<CodSummary> CodSummaryAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var rows = await ctx.Orders.AsNoTracking()
                .Where(o => o.TenantId == tenantId && o.PaymentMethod == PaymentMethod.Cod
                    && (o.Status == OrderStatus.Pending || o.Status == OrderStatus.Packed || o.Status == OrderStatus.Shipped || o.Status == OrderStatus.Delivered))
                .GroupBy(o => o.Status)
                .Select(g => new { Status = g.Key, Count = g.Count(), Total = g.Sum(x => x.TotalVnd) })
                .ToListAsync(ct);
            var done = rows.Where(r => r.Status == OrderStatus.Delivered).ToList();
            var open = rows.Where(r => r.Status != OrderStatus.Delivered).ToList();
            return new CodSummary(done.Sum(r => r.Total), done.Sum(r => r.Count), open.Sum(r => r.Total), open.Sum(r => r.Count));
        }, ct);

    // ---------------- helpers shared with RefundsService ----------------

    public GatewayCredentials Decrypt(PaymentGatewayConfig cfg)
    {
        var s = JsonSerializer.Deserialize<Secrets>(_protector.Unprotect(cfg.CredentialsEnc))!;
        return new GatewayCredentials(cfg.MerchantCode, s.AccessKey, s.SecretKey, cfg.IsSandbox);
    }

    public string ReturnUrl(PaymentProvider p, Guid tenantId) => $"{_opt.PublicApiUrl.TrimEnd('/')}/api/payments/{Route(p)}/return/{tenantId}";
    public string IpnUrl(PaymentProvider p, Guid tenantId) => $"{_opt.PublicApiUrl.TrimEnd('/')}/api/payments/{Route(p)}/ipn/{tenantId}";
    public string ResultPage(string? orderNumber, string status) =>
        $"{_opt.FrontendUrl.TrimEnd('/')}/payment-result?order={Uri.EscapeDataString(orderNumber ?? "")}&status={status}";

    public static string Route(PaymentProvider p) => p == PaymentProvider.VnPay ? "vnpay" : "momo";

    private static PaymentDto ToDto(Payment p) => new(p.Id, p.OrderId, p.Provider, p.Status, p.AmountVnd, p.RefundedVnd, p.TxnRef,
        p.ProviderTransactionId, p.ProviderCode, p.NeedsAttention, p.Note, p.CreatedAt, p.PaidAt);
}
