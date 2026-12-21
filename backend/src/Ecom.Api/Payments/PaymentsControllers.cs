using System.Text.Json;
using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecom.Api.Payments;

/// <summary>
/// Gateway callbacks. Anonymous by necessity: authenticity comes from the HMAC signature checked with the tenant's own secret.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/payments")]
public sealed class PaymentCallbacksController : ControllerBase
{
    private readonly PaymentsService _payments;
    public PaymentCallbacksController(PaymentsService payments) => _payments = payments;

    // VNPay IPN: GET with vnp_* query. The reply format is fixed by VNPay: {"RspCode":"00","Message":"..."}.
    [HttpGet("vnpay/ipn/{tenantId:guid}")]
    public async Task<IActionResult> VnPayIpn(Guid tenantId, CancellationToken ct)
    {
        var o = await _payments.HandleCallbackAsync(tenantId, PaymentProvider.VnPay, Query(), ct);
        return Ok(o.Kind switch
        {
            CallbackOutcomeKind.Ok => new { RspCode = "00", Message = "Confirm Success" },
            CallbackOutcomeKind.AlreadyProcessed => new { RspCode = "02", Message = "Order already confirmed" },
            CallbackOutcomeKind.InvalidSignature => new { RspCode = "97", Message = "Invalid signature" },
            CallbackOutcomeKind.AmountMismatch => new { RspCode = "04", Message = "Invalid amount" },
            _ => new { RspCode = "01", Message = "Order not found" },
        });
    }

    [HttpGet("vnpay/return/{tenantId:guid}")]
    public Task<IActionResult> VnPayReturn(Guid tenantId, CancellationToken ct) => Return(tenantId, PaymentProvider.VnPay, Query(), ct);

    // MoMo IPN: POST JSON. MoMo expects HTTP 204 as acknowledgement; anything else makes it retry.
    [HttpPost("momo/ipn/{tenantId:guid}")]
    public async Task<IActionResult> MomoIpn(Guid tenantId, [FromBody] JsonElement body, CancellationToken ct)
    {
        var o = await _payments.HandleCallbackAsync(tenantId, PaymentProvider.MoMo, Flatten(body), ct);
        return o.Kind is CallbackOutcomeKind.Ok or CallbackOutcomeKind.AlreadyProcessed
            ? NoContent()
            : o.Kind == CallbackOutcomeKind.InvalidSignature ? BadRequest() : NotFound();
    }

    [HttpGet("momo/return/{tenantId:guid}")]
    public Task<IActionResult> MomoReturn(Guid tenantId, CancellationToken ct) => Return(tenantId, PaymentProvider.MoMo, Query(), ct);

    // The browser landing is advisory: it never trusts query values it could not verify, and the IPN may already have settled it.
    private async Task<IActionResult> Return(Guid tenantId, PaymentProvider provider, Dictionary<string, string> fields, CancellationToken ct)
    {
        var o = await _payments.HandleCallbackAsync(tenantId, provider, fields, ct);
        var status = o.Kind is CallbackOutcomeKind.Ok or CallbackOutcomeKind.AlreadyProcessed
            ? (o.Paid ? "paid" : "failed")
            : "unverified";
        return Redirect(_payments.ResultPage(o.OrderNumber, status));
    }

    private Dictionary<string, string> Query() =>
        Request.Query.ToDictionary(kv => kv.Key, kv => kv.Value.ToString());

    private static Dictionary<string, string> Flatten(JsonElement body)
    {
        var d = new Dictionary<string, string>();
        if (body.ValueKind != JsonValueKind.Object) return d;
        foreach (var p in body.EnumerateObject())
            d[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString();
        return d;
    }
}

/// <summary>Staff: gateway setup, payment monitoring, ledger.</summary>
[ApiController]
[Route("api")]
public sealed class PaymentsAdminController : ControllerBase
{
    private readonly PaymentsService _payments;
    public PaymentsAdminController(PaymentsService payments) => _payments = payments;

    [HttpGet("payment-gateways"), RequirePermissions("payment.read")]
    public async Task<IActionResult> Gateways(CancellationToken ct) => Ok(await _payments.ListConfigsAsync(User.RequireTenantId(), ct));

    [HttpPut("payment-gateways/{provider}"), RequirePermissions("payment.config")]
    public async Task<IActionResult> SaveGateway(PaymentProvider provider, SaveGatewayRequest dto, CancellationToken ct) =>
        Ok(await _payments.SaveConfigAsync(User.RequireTenantId(), User.UserId(), provider, dto, ct));

    [HttpGet("payments"), RequirePermissions("payment.read")]
    public async Task<IActionResult> List([FromQuery] PaymentStatus? status, [FromQuery] bool? needsAttention, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _payments.ListAsync(User.RequireTenantId(), status, needsAttention, page, pageSize, ct));

    [HttpGet("payments/{id:guid}"), RequirePermissions("payment.read")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await _payments.GetAsync(User.RequireTenantId(), id, ct));

    [HttpGet("payments/cod-summary"), RequirePermissions("payment.read")]
    public async Task<IActionResult> CodSummary(CancellationToken ct) => Ok(await _payments.CodSummaryAsync(User.RequireTenantId(), ct));

    [HttpGet("payments/ledger"), RequirePermissions("settlement.read")]
    public async Task<IActionResult> Ledger([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct) =>
        Ok(await _payments.LedgerAsync(User.RequireTenantId(), from, to, ct));
}

[ApiController]
[Route("api/refunds")]
public sealed class RefundsController : ControllerBase
{
    private readonly RefundsService _refunds;
    public RefundsController(RefundsService refunds) => _refunds = refunds;

    [HttpGet, RequirePermissions("payment.read")]
    public async Task<IActionResult> List([FromQuery] RefundStatus? status, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _refunds.ListAsync(User.RequireTenantId(), status, page, pageSize, ct));

    [HttpGet("{id:guid}"), RequirePermissions("payment.read")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await _refunds.GetAsync(User.RequireTenantId(), id, ct));

    [HttpPost, RequirePermissions("refund.request")]
    public async Task<IActionResult> RequestRefund(CreateRefundRequest dto, CancellationToken ct) =>
        Ok(await _refunds.RequestAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPost("{id:guid}/approve"), RequirePermissions("refund.approve")]
    public async Task<IActionResult> Approve(Guid id, ReviewRefundRequest dto, CancellationToken ct) =>
        Ok(await _refunds.ReviewAsync(User.RequireTenantId(), User.UserId(), id, true, dto.Note, ct));

    [HttpPost("{id:guid}/reject"), RequirePermissions("refund.approve")]
    public async Task<IActionResult> Reject(Guid id, ReviewRefundRequest dto, CancellationToken ct) =>
        Ok(await _refunds.ReviewAsync(User.RequireTenantId(), User.UserId(), id, false, dto.Note, ct));

    [HttpPost("{id:guid}/execute"), RequirePermissions("refund.execute")]
    public async Task<IActionResult> Execute(Guid id, CancellationToken ct) =>
        Ok(await _refunds.ExecuteAsync(User.RequireTenantId(), User.UserId(), id, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1", ct));

    [HttpPost("{id:guid}/resolve"), RequirePermissions("refund.execute")]
    public async Task<IActionResult> Resolve(Guid id, ResolveRefundRequest dto, CancellationToken ct) =>
        Ok(await _refunds.ResolveAsync(User.RequireTenantId(), User.UserId(), id, dto.Succeeded, dto.Note, ct));
}
