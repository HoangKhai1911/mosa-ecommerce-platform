using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.Extensions.Options;

namespace Ecom.Api.Payments.Gateways;

/// <summary>
/// MoMo v2 (captureWallet). Every request and callback is signed with HMAC-SHA256 over "key=value&amp;..." with keys in a-z order,
/// starting with accessKey. Callbacks (IPN and the browser return) carry the same fields.
/// </summary>
public sealed class MomoGateway : IPaymentGateway
{
    public const long MinAmountVnd = 1_000, MaxAmountVnd = 50_000_000;
    private readonly IHttpClientFactory _http;
    private readonly GatewayUrls _urls;

    public MomoGateway(IHttpClientFactory http, IOptions<GatewayUrls> urls)
    {
        _http = http;
        _urls = urls.Value;
    }

    public PaymentProvider Provider => PaymentProvider.MoMo;

    public async Task<CreatePaymentResult> CreatePaymentAsync(GatewayCredentials c, CreatePaymentRequest r, CancellationToken ct)
    {
        if (r.AmountVnd is < MinAmountVnd or > MaxAmountVnd)
            throw new AppException(400, $"MoMo accepts amounts from {MinAmountVnd:N0} to {MaxAmountVnd:N0} VND");
        if (string.IsNullOrEmpty(c.AccessKey)) throw new AppException(409, "MoMo access key is not configured");

        var requestId = Guid.NewGuid().ToString("N");
        var f = new Dictionary<string, string>
        {
            ["accessKey"] = c.AccessKey,
            ["amount"] = r.AmountVnd.ToString(CultureInfo.InvariantCulture),
            ["extraData"] = "",
            ["ipnUrl"] = r.IpnUrl,
            ["orderId"] = r.TxnRef,
            ["orderInfo"] = r.OrderInfo,
            ["partnerCode"] = c.MerchantCode,
            ["redirectUrl"] = r.ReturnUrl,
            ["requestId"] = requestId,
            ["requestType"] = "captureWallet",
        };
        var body = new Dictionary<string, object>
        {
            ["partnerCode"] = c.MerchantCode, ["requestId"] = requestId, ["amount"] = r.AmountVnd,
            ["orderId"] = r.TxnRef, ["orderInfo"] = r.OrderInfo, ["redirectUrl"] = r.ReturnUrl, ["ipnUrl"] = r.IpnUrl,
            ["requestType"] = "captureWallet", ["extraData"] = "", ["lang"] = "vi",
            ["signature"] = Sign(c.SecretKey, f),
        };

        using var client = _http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(40);
        JsonElement resp;
        try
        {
            var raw = await client.PostAsJsonAsync($"{Host(c)}/v2/gateway/api/create", body, ct);
            resp = await raw.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new AppException(502, "MoMo is not reachable right now, please try again");
        }

        if (resp.ValueKind != JsonValueKind.Object || !resp.TryGetProperty("resultCode", out var rc) || rc.GetInt32() != 0
            || !resp.TryGetProperty("payUrl", out var pu) || pu.GetString() is not { Length: > 0 } payUrl)
        {
            var msg = resp.ValueKind == JsonValueKind.Object && resp.TryGetProperty("message", out var m) ? m.GetString() : "unknown error";
            throw new AppException(502, $"MoMo rejected the payment request: {msg}");
        }
        return new CreatePaymentResult(payUrl);
    }

    public CallbackResult VerifyCallback(GatewayCredentials c, IReadOnlyDictionary<string, string> fields)
    {
        string F(string k) => fields.TryGetValue(k, out var v) ? v : "";
        var signed = new Dictionary<string, string> { ["accessKey"] = c.AccessKey ?? "" };
        foreach (var k in new[] { "amount", "extraData", "message", "orderId", "orderInfo", "orderType", "partnerCode", "payType", "requestId", "responseTime", "resultCode", "transId" })
            signed[k] = F(k);

        var valid = F("signature").Length > 0 && Hmac.Equal(Sign(c.SecretKey, signed), F("signature"))
                    && F("partnerCode") == c.MerchantCode; // a callback meant for another merchant account must not count
        long.TryParse(F("amount"), NumberStyles.None, CultureInfo.InvariantCulture, out var amount);
        return new CallbackResult(valid, F("orderId"), F("resultCode") == "0", amount,
            F("transId").Length == 0 ? null : F("transId"), null, F("resultCode"));
    }

    public async Task<RefundResult> RefundAsync(GatewayCredentials c, RefundCall r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(c.AccessKey)) throw new AppException(409, "MoMo access key is not configured");
        if (!long.TryParse(r.ProviderTransactionId, NumberStyles.None, CultureInfo.InvariantCulture, out var transId))
            return new RefundResult(false, false, null, "NO_TRANS_ID", "The payment has no MoMo transaction id");
        if (r.AmountVnd < MinAmountVnd) return new RefundResult(false, false, null, "MIN_AMOUNT", $"MoMo refunds start at {MinAmountVnd:N0} VND");

        var requestId = Guid.NewGuid().ToString("N");
        var description = r.Reason.Length > 200 ? r.Reason[..200] : r.Reason;
        var f = new Dictionary<string, string>
        {
            ["accessKey"] = c.AccessKey,
            ["amount"] = r.AmountVnd.ToString(CultureInfo.InvariantCulture),
            ["description"] = description,
            ["orderId"] = r.RefundRef,
            ["partnerCode"] = c.MerchantCode,
            ["requestId"] = requestId,
            ["transId"] = transId.ToString(CultureInfo.InvariantCulture),
        };
        var body = new Dictionary<string, object>
        {
            ["partnerCode"] = c.MerchantCode, ["orderId"] = r.RefundRef, ["requestId"] = requestId,
            ["amount"] = r.AmountVnd, ["transId"] = transId, ["lang"] = "vi", ["description"] = description,
            ["signature"] = Sign(c.SecretKey, f),
        };

        using var client = _http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(40);
        try
        {
            var raw = await client.PostAsJsonAsync($"{Host(c)}/v2/gateway/api/refund", body, ct);
            var resp = await raw.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            var code = resp.TryGetProperty("resultCode", out var rc) ? rc.GetInt32() : -1;
            var message = resp.TryGetProperty("message", out var m) ? m.GetString() : null;
            return code switch
            {
                0 => new RefundResult(true, false, r.RefundRef, "0", message),
                7002 => new RefundResult(false, true, null, "7002", message), // still being processed by the payment instrument
                _ => new RefundResult(false, false, null, code.ToString(CultureInfo.InvariantCulture), message),
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new RefundResult(false, true, null, "NETWORK", e.Message); // outcome unknown
        }
    }

    // ---- pure helpers (unit-tested) ----

    /// <summary>Keys sorted a-z, "k=v" joined by '&amp;', HMAC-SHA256 hex. Values are NOT url-encoded.</summary>
    public static string Sign(string secret, IReadOnlyDictionary<string, string> fields) =>
        Hmac.Sha256Hex(secret, string.Join("&", fields.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}")));

    private string Host(GatewayCredentials c) => c.IsSandbox ? _urls.MomoHostSandbox : _urls.MomoHostLive;
}
