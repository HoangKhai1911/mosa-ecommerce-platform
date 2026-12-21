using System.Security.Cryptography;
using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Orders;
using Ecom.Api.Payments;
using Ecom.Api.Payments.Gateways;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Ecom.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>
/// Payment and refund rules against a real SQL Server, with a fake gateway standing in for VNPay (real signing is covered by unit tests).
/// </summary>
public sealed class PaymentsTests : IAsyncLifetime
{
    private sealed class FakeGateway : IPaymentGateway
    {
        public PaymentProvider Provider => PaymentProvider.VnPay;
        public RefundResult NextRefund { get; set; } = new(true, false, "R1", "00", "ok");
        public int RefundCalls;

        public Task<CreatePaymentResult> CreatePaymentAsync(GatewayCredentials c, CreatePaymentRequest r, CancellationToken ct) =>
            Task.FromResult(new CreatePaymentResult("https://pay.test/" + r.TxnRef));

        public CallbackResult VerifyCallback(GatewayCredentials c, IReadOnlyDictionary<string, string> f) =>
            new(f["sig"] == "ok", f["ref"], f["success"] == "1", long.Parse(f["amount"]), "TX1", "20261127200500", f["success"] == "1" ? "00" : "24");

        public Task<RefundResult> RefundAsync(GatewayCredentials c, RefundCall r, CancellationToken ct)
        {
            Interlocked.Increment(ref RefundCalls);
            return Task.FromResult(NextRefund);
        }
    }

    private sealed class NullMailer : IMailer { public Task SendAsync(string to, string subject, string body) => Task.CompletedTask; }

    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly FakeGateway _gw = new();
    private readonly PaymentsService _payments;
    private readonly RefundsService _refunds;
    private readonly CheckoutService _checkout;
    private readonly CartService _cart;
    private readonly OrdersService _orders;
    private readonly InventoryService _inventory;

    private readonly Guid _tenant = Guid.NewGuid();
    private Guid _variant, _user;

    public PaymentsTests()
    {
        _payments = new PaymentsService(_db, new AesGcmSecretProtector(RandomNumberGenerator.GetBytes(32)),
            new GatewayRegistry(new IPaymentGateway[] { _gw }), Options.Create(new PaymentsOptions()));
        _refunds = new RefundsService(_db, _payments, new GatewayRegistry(new IPaymentGateway[] { _gw }));
        _checkout = new CheckoutService(_db, new NullMailer(), NullLogger<CheckoutService>.Instance);
        _cart = new CartService(_db);
        _orders = new OrdersService(_db);
        _inventory = new InventoryService(_db);
    }

    public async Task InitializeAsync()
    {
        _user = await _db.UnscopedAsync(ctx =>
        {
            var u = new User { Email = $"pay-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.Customer };
            ctx.Users.Add(u);
            return Task.FromResult(u.Id);
        });
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = $"p{_tenant:N}"[..20], Name = "Pay test", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        _variant = await _db.InTenantAsync(_tenant, ctx =>
        {
            var p = new Product { TenantId = _tenant, Name = "Lamp", Slug = "lamp", Status = ProductStatus.Active };
            var v = new Variant { TenantId = _tenant, Sku = "LAMP-1", Name = "Std", PriceVnd = 200_000 };
            p.Variants.Add(v);
            ctx.Products.Add(p);
            ctx.CustomerAccounts.Add(new CustomerAccount { TenantId = _tenant, UserId = _user, FullName = "Payer" });
            return Task.FromResult(v.Id);
        });
        await _inventory.AdjustAsync(_tenant, Guid.NewGuid(), new AdjustStockRequest { VariantId = _variant, Delta = 10 }, default);
        await _payments.SaveConfigAsync(_tenant, Guid.NewGuid(), PaymentProvider.VnPay,
            new SaveGatewayRequest { MerchantCode = "TMN123", SecretKey = "SECRET", IsActive = true }, default);
    }

    public async Task DisposeAsync()
    {
        await _db.InSystemAsync(async ctx =>
        {
            foreach (var step in new Func<Task>[]
            {
                () => ctx.LedgerEntries.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.Refunds.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.Payments.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.PaymentGatewayConfigs.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.OrderItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.Orders.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.StockMovements.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.CartItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.InventoryLevels.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.Variants.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.Products.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.CustomerAccounts.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.Warehouses.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync(),
                () => ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync(),
            }) await step();
            return true;
        });
        await _db.UnscopedAsync(async ctx => { await ctx.Users.Where(u => u.Id == _user).ExecuteDeleteAsync(); return true; });
    }

    // ---- helpers ----

    private async Task<OrderDto> PlaceOnlineOrderAsync(int qty = 1)
    {
        await _cart.SetItemAsync(_tenant, _user, new SetCartItemRequest { VariantId = _variant, Quantity = qty }, default);
        return await _checkout.PlaceAsync(_tenant, _user, new PlaceOrderRequest
        {
            ShipName = "Payer", ShipPhone = "0901234567", ShipAddress = "5 Nguyen Hue, District 1", PaymentMethod = PaymentMethod.Online,
        }, default);
    }

    private async Task<Payment> StartAsync(OrderDto o)
    {
        var started = await _payments.StartAsync(_tenant, _user, o.Id, PaymentProvider.VnPay, "1.2.3.4", default);
        Assert.StartsWith("https://pay.test/", started.RedirectUrl);
        return await _db.InTenantAsync(_tenant, ctx => ctx.Payments.AsNoTracking().FirstAsync(p => p.Id == started.PaymentId));
    }

    private Task<CallbackOutcome> CallbackAsync(Payment p, long? amount = null, bool success = true, bool validSig = true) =>
        _payments.HandleCallbackAsync(_tenant, PaymentProvider.VnPay, new Dictionary<string, string>
        {
            ["sig"] = validSig ? "ok" : "bad", ["ref"] = p.TxnRef, ["amount"] = (amount ?? p.AmountVnd).ToString(), ["success"] = success ? "1" : "0",
        }, default);

    private async Task<(int OnHand, int Reserved)> LevelAsync()
    {
        var l = await _db.InTenantAsync(_tenant, ctx => ctx.InventoryLevels.AsNoTracking().FirstAsync(x => x.VariantId == _variant));
        return (l.OnHand, l.Reserved);
    }

    private async Task<Payment> PaidPaymentAsync(int qty = 1)
    {
        var o = await PlaceOnlineOrderAsync(qty);
        var p = await StartAsync(o);
        Assert.Equal(CallbackOutcomeKind.Ok, (await CallbackAsync(p)).Kind);
        return p;
    }

    private Task<Payment> ReloadAsync(Guid id) => _db.InTenantAsync(_tenant, ctx => ctx.Payments.AsNoTracking().FirstAsync(p => p.Id == id));

    // ---- tests ----

    [IntegrationFact]
    public async Task Successful_callback_marks_order_paid_and_books_the_ledger_once()
    {
        var o = await PlaceOnlineOrderAsync();
        var p = await StartAsync(o);

        Assert.Equal(CallbackOutcomeKind.Ok, (await CallbackAsync(p)).Kind);
        Assert.Equal(CallbackOutcomeKind.AlreadyProcessed, (await CallbackAsync(p)).Kind); // IPN retry or browser return

        Assert.Equal(OrderStatus.Paid, (await _orders.GetAsync(_tenant, o.Id, default)).Status);
        var ledger = await _payments.LedgerAsync(_tenant, null, null, default);
        Assert.Equal(o.TotalVnd, ledger.ReceivedVnd);
        Assert.Equal(o.TotalVnd, ledger.NetVnd);
    }

    [IntegrationFact]
    public async Task Concurrent_callbacks_settle_the_payment_exactly_once()
    {
        var p = await StartAsync(await PlaceOnlineOrderAsync());
        var results = await Task.WhenAll(CallbackAsync(p), CallbackAsync(p), CallbackAsync(p));
        Assert.Single(results, r => r.Kind == CallbackOutcomeKind.Ok);
        Assert.Equal(2, results.Count(r => r.Kind == CallbackOutcomeKind.AlreadyProcessed));
        Assert.Equal(p.AmountVnd, (await _payments.LedgerAsync(_tenant, null, null, default)).ReceivedVnd);
    }

    [IntegrationFact]
    public async Task Forged_or_wrong_amount_callbacks_do_not_pay_the_order()
    {
        var o = await PlaceOnlineOrderAsync();
        var p = await StartAsync(o);

        Assert.Equal(CallbackOutcomeKind.InvalidSignature, (await CallbackAsync(p, validSig: false)).Kind);
        Assert.Equal(CallbackOutcomeKind.AmountMismatch, (await CallbackAsync(p, amount: 1)).Kind);

        Assert.Equal(OrderStatus.Pending, (await _orders.GetAsync(_tenant, o.Id, default)).Status);
        Assert.Equal(PaymentStatus.Pending, (await ReloadAsync(p.Id)).Status);
    }

    [IntegrationFact]
    public async Task A_failed_payment_leaves_the_order_pending_and_a_new_attempt_is_possible()
    {
        var o = await PlaceOnlineOrderAsync();
        var p = await StartAsync(o);
        await CallbackAsync(p, success: false);
        Assert.Equal(PaymentStatus.Failed, (await ReloadAsync(p.Id)).Status);
        Assert.Equal(OrderStatus.Pending, (await _orders.GetAsync(_tenant, o.Id, default)).Status);

        var second = await StartAsync(o);
        Assert.NotEqual(p.TxnRef, second.TxnRef); // every attempt has its own reference
        Assert.Equal(CallbackOutcomeKind.Ok, (await CallbackAsync(second)).Kind);
        Assert.Equal(OrderStatus.Paid, (await _orders.GetAsync(_tenant, o.Id, default)).Status);
    }

    [IntegrationFact]
    public async Task Money_arriving_after_the_order_expired_is_flagged_for_a_refund()
    {
        var o = await PlaceOnlineOrderAsync();
        var p = await StartAsync(o);
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.Orders.Where(x => x.Id == o.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ReservedUntil, DateTime.UtcNow.AddMinutes(-1)));
            return true;
        });
        await new ReservationExpiryService(_db, NullLogger<ReservationExpiryService>.Instance).RunOnceAsync(default);
        Assert.Equal(OrderStatus.Cancelled, (await _orders.GetAsync(_tenant, o.Id, default)).Status);

        await CallbackAsync(p);

        var after = await ReloadAsync(p.Id);
        Assert.Equal(PaymentStatus.Succeeded, after.Status);
        Assert.True(after.NeedsAttention);
        Assert.Equal(OrderStatus.Cancelled, (await _orders.GetAsync(_tenant, o.Id, default)).Status); // the order is not resurrected
    }

    [IntegrationFact]
    public async Task An_expired_order_cannot_start_a_new_payment()
    {
        var o = await PlaceOnlineOrderAsync();
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.Orders.Where(x => x.Id == o.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ReservedUntil, DateTime.UtcNow.AddMinutes(-1)));
            return true;
        });
        var e = await Assert.ThrowsAsync<AppException>(() => _payments.StartAsync(_tenant, _user, o.Id, PaymentProvider.VnPay, "1.2.3.4", default));
        Assert.Equal(409, e.Status);
    }

    [IntegrationFact]
    public async Task Full_refund_needs_a_second_person_and_returns_money_and_stock()
    {
        var p = await PaidPaymentAsync(qty: 2);
        Assert.Equal((10, 2), await LevelAsync());
        var requester = Guid.NewGuid();
        var approver = Guid.NewGuid();

        var refund = await _refunds.RequestAsync(_tenant, requester, new CreateRefundRequest { PaymentId = p.Id, AmountVnd = p.AmountVnd, Reason = "Customer changed mind" }, default);
        var self = await Assert.ThrowsAsync<AppException>(() => _refunds.ReviewAsync(_tenant, requester, refund.Id, true, null, default));
        Assert.Equal(403, self.Status);
        await Assert.ThrowsAsync<AppException>(() => _refunds.ExecuteAsync(_tenant, approver, refund.Id, "1.2.3.4", default)); // not approved yet

        await _refunds.ReviewAsync(_tenant, approver, refund.Id, true, null, default);
        var done = await _refunds.ExecuteAsync(_tenant, approver, refund.Id, "1.2.3.4", default);

        Assert.Equal(RefundStatus.Succeeded, done.Status);
        Assert.Equal(p.AmountVnd, (await ReloadAsync(p.Id)).RefundedVnd);
        Assert.Equal(OrderStatus.Refunded, (await _orders.GetAsync(_tenant, p.OrderId, default)).Status);
        Assert.Equal((10, 0), await LevelAsync()); // the unshipped goods went back on the shelf
        Assert.Equal(0, (await _payments.LedgerAsync(_tenant, null, null, default)).NetVnd);
        await Assert.ThrowsAsync<AppException>(() => _refunds.ExecuteAsync(_tenant, approver, refund.Id, "1.2.3.4", default)); // not twice
        Assert.Equal(1, _gw.RefundCalls);
    }

    [IntegrationFact]
    public async Task Partial_refunds_cannot_exceed_what_was_paid()
    {
        var p = await PaidPaymentAsync();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        var first = await _refunds.RequestAsync(_tenant, a, new CreateRefundRequest { PaymentId = p.Id, AmountVnd = 50_000, Reason = "Damaged corner" }, default);
        // A second open request is checked against the remaining amount, including requests not yet executed.
        var tooMuch = await Assert.ThrowsAsync<AppException>(() =>
            _refunds.RequestAsync(_tenant, a, new CreateRefundRequest { PaymentId = p.Id, AmountVnd = p.AmountVnd - 49_999, Reason = "Too much" }, default));
        Assert.Equal(400, tooMuch.Status);

        await _refunds.ReviewAsync(_tenant, b, first.Id, true, null, default);
        await _refunds.ExecuteAsync(_tenant, b, first.Id, "1.2.3.4", default);

        var after = await ReloadAsync(p.Id);
        Assert.Equal(50_000, after.RefundedVnd);
        Assert.Equal(OrderStatus.Paid, (await _orders.GetAsync(_tenant, p.OrderId, default)).Status); // partial: order stays paid
    }

    [IntegrationFact]
    public async Task A_gateway_refusal_releases_the_reserved_amount_and_allows_a_retry()
    {
        var p = await PaidPaymentAsync();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var r = await _refunds.RequestAsync(_tenant, a, new CreateRefundRequest { PaymentId = p.Id, AmountVnd = 30_000, Reason = "Test refusal" }, default);
        await _refunds.ReviewAsync(_tenant, b, r.Id, true, null, default);

        _gw.NextRefund = new RefundResult(false, false, null, "91", "Transaction not found");
        var failed = await _refunds.ExecuteAsync(_tenant, b, r.Id, "1.2.3.4", default);
        Assert.Equal(RefundStatus.Failed, failed.Status);
        Assert.Equal(0, (await ReloadAsync(p.Id)).RefundedVnd);

        _gw.NextRefund = new RefundResult(true, false, "R2", "00", "ok");
        Assert.Equal(RefundStatus.Succeeded, (await _refunds.ExecuteAsync(_tenant, b, r.Id, "1.2.3.4", default)).Status);
        Assert.Equal(30_000, (await ReloadAsync(p.Id)).RefundedVnd);
    }

    [IntegrationFact]
    public async Task An_unknown_gateway_outcome_stays_processing_until_a_human_resolves_it()
    {
        var p = await PaidPaymentAsync();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var r = await _refunds.RequestAsync(_tenant, a, new CreateRefundRequest { PaymentId = p.Id, AmountVnd = p.AmountVnd, Reason = "Timeout case" }, default);
        await _refunds.ReviewAsync(_tenant, b, r.Id, true, null, default);

        _gw.NextRefund = new RefundResult(false, true, null, "NETWORK", "timeout");
        var pending = await _refunds.ExecuteAsync(_tenant, b, r.Id, "1.2.3.4", default);
        Assert.Equal(RefundStatus.Processing, pending.Status);
        Assert.Equal(p.AmountVnd, (await ReloadAsync(p.Id)).RefundedVnd); // money stays reserved: no double refund possible
        await Assert.ThrowsAsync<AppException>(() => _refunds.ExecuteAsync(_tenant, b, r.Id, "1.2.3.4", default));

        var resolved = await _refunds.ResolveAsync(_tenant, b, r.Id, succeeded: true, "Seen in portal", default);
        Assert.Equal(RefundStatus.Succeeded, resolved.Status);
        Assert.Equal(OrderStatus.Refunded, (await _orders.GetAsync(_tenant, p.OrderId, default)).Status);
    }

    [IntegrationFact]
    public async Task Refunds_are_refused_for_unpaid_payments()
    {
        var o = await PlaceOnlineOrderAsync();
        var p = await StartAsync(o); // never completed
        var e = await Assert.ThrowsAsync<AppException>(() =>
            _refunds.RequestAsync(_tenant, Guid.NewGuid(), new CreateRefundRequest { PaymentId = p.Id, AmountVnd = 1000, Reason = "Nothing paid" }, default));
        Assert.Equal(409, e.Status);
    }

    [IntegrationFact]
    public async Task Online_checkout_is_refused_when_no_gateway_is_active()
    {
        await _payments.SaveConfigAsync(_tenant, Guid.NewGuid(), PaymentProvider.VnPay,
            new SaveGatewayRequest { MerchantCode = "TMN123", IsActive = false }, default); // keeps the stored secret, switches off
        var e = await Assert.ThrowsAsync<AppException>(() => PlaceOnlineOrderAsync());
        Assert.Equal(400, e.Status);
    }

    [IntegrationFact]
    public async Task Stored_secrets_are_encrypted_and_never_listed()
    {
        var raw = await _db.InTenantAsync(_tenant, ctx => ctx.PaymentGatewayConfigs.AsNoTracking().Select(c => c.CredentialsEnc).FirstAsync());
        Assert.DoesNotContain("SECRET", raw);
        var list = await _payments.ListConfigsAsync(_tenant, default);
        Assert.True(list.Single().HasSecret);
    }
}
