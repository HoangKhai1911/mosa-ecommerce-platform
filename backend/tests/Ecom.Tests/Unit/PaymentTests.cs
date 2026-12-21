using System.Security.Cryptography;
using Ecom.Api.Payments.Gateways;
using Ecom.Domain;
using Ecom.Infrastructure.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecom.Tests.Unit;

// Expected values below were produced by an independent implementation (Python hmac/urllib) of the documented algorithms,
// so these tests catch mistakes in field order, encoding and hashing. They cannot prove the gateway's own spec is read correctly:
// that is confirmed only by a sandbox transaction.
public class VnPaySigningTests
{
    private static VnPayGateway Gateway() => new(null!, Options.Create(new GatewayUrls()));
    private static readonly GatewayCredentials Creds = new("TMN123", null, "SECRET", true);

    [Fact]
    public void Pay_url_is_sorted_url_encoded_and_signed_with_hmac_sha512()
    {
        var p = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Version"] = "2.1.0", ["vnp_Command"] = "pay", ["vnp_TmnCode"] = "TMN123", ["vnp_Amount"] = "15000000",
            ["vnp_CreateDate"] = "20261127200000", ["vnp_CurrCode"] = "VND", ["vnp_IpAddr"] = "127.0.0.1", ["vnp_Locale"] = "vn",
            ["vnp_OrderInfo"] = "thanh toan don hang OD1", ["vnp_OrderType"] = "other",
            ["vnp_ReturnUrl"] = "http://localhost:3001/api/payments/vnpay/return/abc", ["vnp_TxnRef"] = "0123456789abcdef",
        };
        var url = VnPayGateway.BuildSignedUrl("https://x/pay", p, "SECRET");
        Assert.Equal("https://x/pay?vnp_Amount=15000000&vnp_Command=pay&vnp_CreateDate=20261127200000&vnp_CurrCode=VND&vnp_IpAddr=127.0.0.1" +
            "&vnp_Locale=vn&vnp_OrderInfo=thanh+toan+don+hang+OD1&vnp_OrderType=other" +
            "&vnp_ReturnUrl=http%3A%2F%2Flocalhost%3A3001%2Fapi%2Fpayments%2Fvnpay%2Freturn%2Fabc&vnp_TmnCode=TMN123&vnp_TxnRef=0123456789abcdef" +
            "&vnp_Version=2.1.0&vnp_SecureHash=edef9c6951e61042fec8c520d4b72d6a338d0f53e78d79d82771ba17c2efbdc76d39fb4d889bd31a5f7e9772c4da11f43ab3a1f35051bc5199b7d9784c0d8f20", url);
    }

    private static Dictionary<string, string> Callback() => new()
    {
        ["vnp_Amount"] = "15000000", ["vnp_ResponseCode"] = "00", ["vnp_TransactionNo"] = "14012345", ["vnp_TransactionStatus"] = "00",
        ["vnp_TxnRef"] = "0123456789abcdef", ["vnp_PayDate"] = "20261127200500", ["vnp_OrderInfo"] = "thanh toan don hang OD1",
        ["vnp_SecureHash"] = "e5b7c7bc2c3e78b74b8de60bd5d6aae5caf377b00befbc3aa15ce01ec4ef6af8df2eacca49808e546d84604179626c23b82449f407b50b82e8585295d57d4539",
    };

    [Fact]
    public void A_correctly_signed_callback_is_accepted_and_amount_is_divided_by_100()
    {
        var r = Gateway().VerifyCallback(Creds, Callback());
        Assert.True(r.SignatureValid);
        Assert.True(r.Success);
        Assert.Equal(150_000, r.AmountVnd);
        Assert.Equal("14012345", r.ProviderTransactionId);
        Assert.Equal("0123456789abcdef", r.TxnRef);
    }

    [Fact]
    public void A_tampered_callback_is_rejected()
    {
        var c = Callback();
        c["vnp_Amount"] = "100"; // attacker lowers the price
        Assert.False(Gateway().VerifyCallback(Creds, c).SignatureValid);
        var d = Callback();
        d.Remove("vnp_SecureHash");
        Assert.False(Gateway().VerifyCallback(Creds, d).SignatureValid);
        Assert.False(Gateway().VerifyCallback(Creds with { SecretKey = "OTHER" }, Callback()).SignatureValid);
    }

    [Fact]
    public void Extra_secure_hash_type_field_is_ignored_when_verifying()
    {
        var c = Callback();
        c["vnp_SecureHashType"] = "HmacSHA512";
        Assert.True(Gateway().VerifyCallback(Creds, c).SignatureValid);
    }

    [Fact]
    public void Changing_the_response_code_breaks_the_signature()
    {
        var c = Callback();
        c["vnp_ResponseCode"] = "24"; // a forged "failed" or "success" code must not verify either
        Assert.False(Gateway().VerifyCallback(Creds, c).SignatureValid);
    }

    [Fact]
    public void Refund_request_hash_uses_the_documented_pipe_order()
    {
        var b = new Dictionary<string, string>
        {
            ["vnp_RequestId"] = "req1", ["vnp_Version"] = "2.1.0", ["vnp_Command"] = "refund", ["vnp_TmnCode"] = "TMN123",
            ["vnp_TransactionType"] = "02", ["vnp_TxnRef"] = "0123456789abcdef", ["vnp_Amount"] = "15000000", ["vnp_TransactionNo"] = "14012345",
            ["vnp_TransactionDate"] = "20261127200000", ["vnp_CreateBy"] = "staff", ["vnp_CreateDate"] = "20261127210000",
            ["vnp_IpAddr"] = "127.0.0.1", ["vnp_OrderInfo"] = "hoan tien",
        };
        Assert.Equal("req1|2.1.0|refund|TMN123|02|0123456789abcdef|15000000|14012345|20261127200000|staff|20261127210000|127.0.0.1|hoan tien",
            VnPayGateway.RefundRequestHashData(b));
    }

    [Fact]
    public void Helpers()
    {
        Assert.Equal("20261127200000", VnPayGateway.Gmt7(new DateTime(2026, 11, 27, 13, 0, 0, DateTimeKind.Utc))); // UTC+7
        Assert.Equal("127.0.0.1", VnPayGateway.SafeIp("::1"));
        Assert.Equal("1.2.3.4", VnPayGateway.SafeIp("1.2.3.4"));
        Assert.Equal("hoan tien don od1", VnPayGateway.AsciiInfo("Hoàn tiền đơn OD1!"));
    }
}

public class MomoSigningTests
{
    private static MomoGateway Gateway() => new(null!, Options.Create(new GatewayUrls()));
    private static readonly GatewayCredentials Creds = new("MOMO1", "AK", "SK", true);

    [Fact]
    public void Create_request_signature_matches_the_independent_vector()
    {
        var f = new Dictionary<string, string>
        {
            ["accessKey"] = "AK", ["amount"] = "50000", ["extraData"] = "", ["ipnUrl"] = "http://x/ipn", ["orderId"] = "ord1",
            ["orderInfo"] = "pay ord1", ["partnerCode"] = "MOMO1", ["redirectUrl"] = "http://x/ret", ["requestId"] = "rq1", ["requestType"] = "captureWallet",
        };
        Assert.Equal("5f3c744ef69ce6585aa1ba6bd2467a77bd47eb81e09b7f7a6237ceff51e187bd", MomoGateway.Sign("SK", f));
    }

    private static Dictionary<string, string> Ipn() => new()
    {
        ["amount"] = "50000", ["extraData"] = "", ["message"] = "Successful.", ["orderId"] = "ord1", ["orderInfo"] = "pay ord1",
        ["orderType"] = "momo_wallet", ["partnerCode"] = "MOMO1", ["payType"] = "qr", ["requestId"] = "rq1",
        ["responseTime"] = "1700000000000", ["resultCode"] = "0", ["transId"] = "4000111",
        ["signature"] = "942da5bd331c17a0f134e16354a2eb945be265c2d26c6d929110c895beb231a0",
    };

    [Fact]
    public void A_correctly_signed_ipn_is_accepted()
    {
        var r = Gateway().VerifyCallback(Creds, Ipn());
        Assert.True(r.SignatureValid);
        Assert.True(r.Success);
        Assert.Equal(50_000, r.AmountVnd);
        Assert.Equal("ord1", r.TxnRef);
        Assert.Equal("4000111", r.ProviderTransactionId);
    }

    [Fact]
    public void Tampered_or_foreign_ipns_are_rejected()
    {
        var a = Ipn(); a["amount"] = "1000";
        Assert.False(Gateway().VerifyCallback(Creds, a).SignatureValid);
        var b = Ipn(); b["resultCode"] = "1006";
        Assert.False(Gateway().VerifyCallback(Creds, b).SignatureValid);
        Assert.False(Gateway().VerifyCallback(Creds with { SecretKey = "x" }, Ipn()).SignatureValid);
        Assert.False(Gateway().VerifyCallback(Creds with { MerchantCode = "OTHER" }, Ipn()).SignatureValid); // different merchant account
        var c = Ipn(); c.Remove("signature");
        Assert.False(Gateway().VerifyCallback(Creds, c).SignatureValid);
    }
}

public class SecretProtectorAndRefundRuleTests
{
    private static AesGcmSecretProtector New() => new(RandomNumberGenerator.GetBytes(32));

    [Fact]
    public void Round_trip_and_unique_ciphertexts()
    {
        var p = New();
        var a = p.Protect("{\"secretKey\":\"abc\"}");
        Assert.DoesNotContain("abc", a);
        Assert.NotEqual(a, p.Protect("{\"secretKey\":\"abc\"}")); // fresh nonce every time
        Assert.Equal("{\"secretKey\":\"abc\"}", p.Unprotect(a));
    }

    [Fact]
    public void Tampering_or_a_wrong_key_is_detected()
    {
        var p = New();
        var raw = Convert.FromBase64String(p.Protect("secret"));
        raw[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => p.Unprotect(Convert.ToBase64String(raw)));
        Assert.ThrowsAny<CryptographicException>(() => New().Unprotect(p.Protect("secret")));
    }

    [Fact]
    public void Key_must_be_32_bytes() => Assert.Throws<ArgumentException>(() => new AesGcmSecretProtector(new byte[16]));

    [Fact]
    public void Requester_cannot_approve_own_refund()
    {
        var a = Guid.NewGuid();
        Assert.False(RefundRules.CanApprove(a, a));
        Assert.True(RefundRules.CanApprove(a, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(RefundStatus.Requested, RefundStatus.Approved, true)]
    [InlineData(RefundStatus.Requested, RefundStatus.Processing, false)] // cannot skip approval
    [InlineData(RefundStatus.Approved, RefundStatus.Processing, true)]
    [InlineData(RefundStatus.Processing, RefundStatus.Succeeded, true)]
    [InlineData(RefundStatus.Failed, RefundStatus.Processing, true)]
    [InlineData(RefundStatus.Succeeded, RefundStatus.Processing, false)]
    [InlineData(RefundStatus.Rejected, RefundStatus.Approved, false)]
    public void Refund_transitions(RefundStatus from, RefundStatus to, bool ok) => Assert.Equal(ok, RefundRules.CanTransition(from, to));

    [Theory]
    [InlineData(OrderStatus.Paid, true)]
    [InlineData(OrderStatus.Delivered, true)]
    [InlineData(OrderStatus.Cancelled, true)]
    [InlineData(OrderStatus.Pending, false)]
    [InlineData(OrderStatus.Packed, false)]
    [InlineData(OrderStatus.Shipped, false)]
    public void Which_order_states_allow_refunds(OrderStatus s, bool ok) => Assert.Equal(ok, RefundRules.OrderAllowsRefund(s));
}
