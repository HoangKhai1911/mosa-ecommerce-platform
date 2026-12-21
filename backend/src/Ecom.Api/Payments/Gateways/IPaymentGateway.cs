using Ecom.Domain;

namespace Ecom.Api.Payments.Gateways;

/// <summary>Decrypted per-tenant credentials. Exists only in memory for the duration of one call.</summary>
public sealed record GatewayCredentials(string MerchantCode, string? AccessKey, string SecretKey, bool IsSandbox);

public sealed record CreatePaymentRequest(
    string TxnRef, long AmountVnd, string OrderInfo, string ReturnUrl, string IpnUrl,
    string ClientIp, DateTime CreatedAtUtc, DateTime ExpireAtUtc);

public sealed record CreatePaymentResult(string RedirectUrl);

/// <summary>Result of checking a return/IPN callback. Never trust any field unless SignatureValid is true.</summary>
public sealed record CallbackResult(
    bool SignatureValid, string TxnRef, bool Success, long AmountVnd,
    string? ProviderTransactionId, string? PayDate, string Code);

public sealed record RefundCall(
    string RefundRef, string TxnRef, long AmountVnd, bool IsFullRefund, string? ProviderTransactionId,
    DateTime PaymentCreatedAtUtc, string RequestedBy, string Reason, string ClientIp);

/// <summary>Success = the gateway confirmed. Pending = unknown/in progress (needs a human check). Neither = definitely failed.</summary>
public sealed record RefundResult(bool Success, bool Pending, string? ProviderRefundId, string Code, string? Message);

public interface IPaymentGateway
{
    PaymentProvider Provider { get; }
    Task<CreatePaymentResult> CreatePaymentAsync(GatewayCredentials c, CreatePaymentRequest r, CancellationToken ct);
    CallbackResult VerifyCallback(GatewayCredentials c, IReadOnlyDictionary<string, string> fields);
    Task<RefundResult> RefundAsync(GatewayCredentials c, RefundCall r, CancellationToken ct);
}

public interface IGatewayRegistry
{
    IPaymentGateway Get(PaymentProvider provider);
}

public sealed class GatewayRegistry : IGatewayRegistry
{
    private readonly Dictionary<PaymentProvider, IPaymentGateway> _map;
    public GatewayRegistry(IEnumerable<IPaymentGateway> gateways) => _map = gateways.ToDictionary(g => g.Provider);
    public IPaymentGateway Get(PaymentProvider provider) =>
        _map.TryGetValue(provider, out var g) ? g : throw new InvalidOperationException($"No gateway registered for {provider}");
}

/// <summary>Gateway endpoints. Defaults are the public sandbox hosts; production hosts come from your gateway contract.</summary>
public sealed class GatewayUrls
{
    public string VnPayPaySandbox { get; set; } = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";
    public string VnPayPayLive { get; set; } = "https://pay.vnpay.vn/vpcpay.html";
    public string VnPayApiSandbox { get; set; } = "https://sandbox.vnpayment.vn/merchant_webapi/api/transaction";
    public string VnPayApiLive { get; set; } = "https://pay.vnpay.vn/merchant_webapi/api/transaction";
    public string MomoHostSandbox { get; set; } = "https://test-payment.momo.vn";
    public string MomoHostLive { get; set; } = "https://payment.momo.vn";
}

internal static class Hmac
{
    public static string Sha512Hex(string key, string data) => Hex(new System.Security.Cryptography.HMACSHA512(System.Text.Encoding.UTF8.GetBytes(key)), data);
    public static string Sha256Hex(string key, string data) => Hex(new System.Security.Cryptography.HMACSHA256(System.Text.Encoding.UTF8.GetBytes(key)), data);

    private static string Hex(System.Security.Cryptography.HMAC h, string data)
    {
        using (h) return Convert.ToHexString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(data))).ToLowerInvariant();
    }

    /// <summary>Constant-time, case-insensitive hex comparison.</summary>
    public static bool Equal(string a, string b)
    {
        var x = System.Text.Encoding.ASCII.GetBytes(a.ToLowerInvariant());
        var y = System.Text.Encoding.ASCII.GetBytes(b.ToLowerInvariant());
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(x, y);
    }
}
