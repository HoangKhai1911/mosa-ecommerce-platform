using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.Extensions.Options;

namespace Ecom.Api.Payments.Gateways;

/// <summary>
/// VNPay 2.1.0. Pay link and callbacks: parameters sorted by key, values URL-encoded, HMAC-SHA512 over the encoded query.
/// Refund: JSON POST signed over a '|' joined field list (see VNPay "truy van va hoan tien" spec). Amounts are VND x 100.
/// Dates are GMT+7, format yyyyMMddHHmmss.
/// </summary>
public sealed class VnPayGateway : IPaymentGateway
{
    private readonly IHttpClientFactory _http;
    private readonly GatewayUrls _urls;

    public VnPayGateway(IHttpClientFactory http, IOptions<GatewayUrls> urls)
    {
        _http = http;
        _urls = urls.Value;
    }

    public PaymentProvider Provider => PaymentProvider.VnPay;

    public Task<CreatePaymentResult> CreatePaymentAsync(GatewayCredentials c, CreatePaymentRequest r, CancellationToken ct)
    {
        var p = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Version"] = "2.1.0",
            ["vnp_Command"] = "pay",
            ["vnp_TmnCode"] = c.MerchantCode,
            ["vnp_Amount"] = (r.AmountVnd * 100).ToString(CultureInfo.InvariantCulture),
            ["vnp_CreateDate"] = Gmt7(r.CreatedAtUtc),
            ["vnp_CurrCode"] = "VND",
            ["vnp_IpAddr"] = SafeIp(r.ClientIp),
            ["vnp_Locale"] = "vn",
            ["vnp_OrderInfo"] = AsciiInfo(r.OrderInfo),
            ["vnp_OrderType"] = "other",
            ["vnp_ReturnUrl"] = r.ReturnUrl,
            ["vnp_TxnRef"] = r.TxnRef,
            ["vnp_ExpireDate"] = Gmt7(r.ExpireAtUtc),
        };
        var baseUrl = c.IsSandbox ? _urls.VnPayPaySandbox : _urls.VnPayPayLive;
        return Task.FromResult(new CreatePaymentResult(BuildSignedUrl(baseUrl, p, c.SecretKey)));
    }

    public CallbackResult VerifyCallback(GatewayCredentials c, IReadOnlyDictionary<string, string> fields)
    {
        var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in fields)
            if (k.StartsWith("vnp_", StringComparison.Ordinal) && k is not "vnp_SecureHash" and not "vnp_SecureHashType")
                data[k] = v;

        var given = fields.TryGetValue("vnp_SecureHash", out var h) ? h : "";
        var valid = given.Length > 0 && Hmac.Equal(Hmac.Sha512Hex(c.SecretKey, Query(data)), given);

        string F(string k) => fields.TryGetValue(k, out var v) ? v : "";
        long.TryParse(F("vnp_Amount"), NumberStyles.None, CultureInfo.InvariantCulture, out var raw);
        var status = F("vnp_TransactionStatus");
        var success = F("vnp_ResponseCode") == "00" && (status.Length == 0 || status == "00");
        return new CallbackResult(valid, F("vnp_TxnRef"), success, raw / 100, NullIfEmpty(F("vnp_TransactionNo")),
            NullIfEmpty(F("vnp_PayDate")), F("vnp_ResponseCode"));
    }

    public async Task<RefundResult> RefundAsync(GatewayCredentials c, RefundCall r, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var body = new Dictionary<string, string>
        {
            ["vnp_RequestId"] = r.RefundRef,
            ["vnp_Version"] = "2.1.0",
            ["vnp_Command"] = "refund",
            ["vnp_TmnCode"] = c.MerchantCode,
            ["vnp_TransactionType"] = r.IsFullRefund ? "02" : "03",
            ["vnp_TxnRef"] = r.TxnRef,
            ["vnp_Amount"] = (r.AmountVnd * 100).ToString(CultureInfo.InvariantCulture),
            ["vnp_OrderInfo"] = AsciiInfo(r.Reason),
            ["vnp_TransactionNo"] = r.ProviderTransactionId ?? "",
            ["vnp_TransactionDate"] = Gmt7(r.PaymentCreatedAtUtc),
            ["vnp_CreateBy"] = AsciiInfo(r.RequestedBy),
            ["vnp_CreateDate"] = Gmt7(now),
            ["vnp_IpAddr"] = SafeIp(r.ClientIp),
        };
        body["vnp_SecureHash"] = Hmac.Sha512Hex(c.SecretKey, RefundRequestHashData(body));

        var url = c.IsSandbox ? _urls.VnPayApiSandbox : _urls.VnPayApiLive;
        using var client = _http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(40);
        HttpResponseMessage resp;
        try { resp = await client.PostAsJsonAsync(url, body, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            // We cannot know whether VNPay processed it: do not claim failure.
            return new RefundResult(false, true, null, "NETWORK", e.Message);
        }

        var json = await resp.Content.ReadAsStringAsync(ct);
        Dictionary<string, JsonElement>? parsed;
        try { parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json); }
        catch (JsonException) { parsed = null; }
        if (parsed is null) return new RefundResult(false, true, null, "BAD_RESPONSE", $"HTTP {(int)resp.StatusCode}");

        string F(string k) => parsed.TryGetValue(k, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()) : "";
        var code = F("vnp_ResponseCode");
        var signatureOk = Hmac.Equal(Hmac.Sha512Hex(c.SecretKey, RefundResponseHashData(F)), F("vnp_SecureHash"));
        if (!signatureOk) return new RefundResult(false, true, null, code, "Response signature invalid; verify with VNPay before retrying");
        return code == "00"
            ? new RefundResult(true, false, NullIfEmpty(F("vnp_TransactionNo")), code, F("vnp_Message"))
            : new RefundResult(false, false, null, code, F("vnp_Message"));
    }

    // ---- pure helpers (unit-tested) ----

    public static string Query(SortedDictionary<string, string> p) =>
        string.Join("&", p.Where(kv => kv.Value.Length > 0)
            .Select(kv => $"{WebUtility.UrlEncode(kv.Key)}={WebUtility.UrlEncode(kv.Value)}"));

    public static string BuildSignedUrl(string baseUrl, SortedDictionary<string, string> p, string secret)
    {
        var q = Query(p);
        return $"{baseUrl}?{q}&vnp_SecureHash={Hmac.Sha512Hex(secret, q)}";
    }

    public static string RefundRequestHashData(IReadOnlyDictionary<string, string> b) => string.Join("|", new[]
    {
        "vnp_RequestId", "vnp_Version", "vnp_Command", "vnp_TmnCode", "vnp_TransactionType", "vnp_TxnRef", "vnp_Amount",
        "vnp_TransactionNo", "vnp_TransactionDate", "vnp_CreateBy", "vnp_CreateDate", "vnp_IpAddr", "vnp_OrderInfo",
    }.Select(k => b.TryGetValue(k, out var v) ? v : ""));

    public static string RefundResponseHashData(Func<string, string> f) => string.Join("|", new[]
    {
        "vnp_ResponseId", "vnp_Command", "vnp_ResponseCode", "vnp_Message", "vnp_TmnCode", "vnp_TxnRef", "vnp_Amount",
        "vnp_BankCode", "vnp_PayDate", "vnp_TransactionNo", "vnp_TransactionType", "vnp_TransactionStatus", "vnp_OrderInfo",
    }.Select(f));

    public static string Gmt7(DateTime utc) => utc.AddHours(7).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    /// <summary>VNPay rejects IPv6 and some proxies give "::1"; fall back to a valid IPv4.</summary>
    public static string SafeIp(string ip) => IPAddress.TryParse(ip, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? ip : "127.0.0.1";

    /// <summary>VNPay asks for unaccented Vietnamese without special characters in free-text fields.</summary>
    public static string AsciiInfo(string s)
    {
        var slug = Slugs.From(s, 200).Replace('-', ' ');
        return slug.Length == 0 ? "thanh toan" : slug;
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;
}
