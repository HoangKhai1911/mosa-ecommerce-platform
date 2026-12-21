using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ecom.Api.Catalog;
using Ecom.Api.Common;
using Ecom.Api.Inventory;
using Ecom.Api.Promotions;
using Ecom.Domain;

namespace Ecom.Api.Changes;

/// <summary>Body of a coupon switch request: there is nothing to say beyond which coupon, so the payload is an empty object.</summary>
public sealed class EmptyPayload { }

/// <summary>
/// Reads, checks and stores the payload of a change request. A payload is the exact body the direct edit endpoint takes, so a proposal
/// is held to the same rules as an edit (ranges, lengths, unknown fields) the moment it is sent, not only when the owner approves it.
/// </summary>
public static class ChangePayloads
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // same as the API: unknown fields are an error
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return o;
    }

    public static Type TypeFor(string kind) => kind switch
    {
        ChangeKinds.ProductCreate => typeof(CreateProductRequest),
        ChangeKinds.ProductUpdate => typeof(UpdateProductRequest),
        ChangeKinds.VariantAdd => typeof(VariantInput),
        ChangeKinds.VariantUpdate => typeof(UpdateVariantRequest),
        ChangeKinds.StockAdjust => typeof(AdjustStockRequest),
        ChangeKinds.CouponCreate => typeof(CouponRequest),
        ChangeKinds.CouponActivate or ChangeKinds.CouponDeactivate => typeof(EmptyPayload),
        _ => throw new AppException(400, "Unknown kind of change"),
    };

    /// <summary>Turns what the client sent into the typed request, or throws a 400 that names the first problem.</summary>
    public static object Parse(string kind, JsonElement payload)
    {
        var type = TypeFor(kind);
        object? value;
        try
        {
            value = payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                ? (type == typeof(EmptyPayload) ? new EmptyPayload() : null)
                : payload.Deserialize(type, Options);
        }
        catch (JsonException e)
        {
            throw new AppException(400, $"The proposed values are not valid ({e.Path ?? "payload"}).");
        }
        if (value is null) throw new AppException(400, "The proposed values are missing.");

        var results = new List<ValidationResult>();
        Check(value, results);
        if (results.Count > 0) throw new AppException(400, results[0].ErrorMessage ?? "The proposed values are not valid.");

        if (value is AdjustStockRequest s)
        {
            if (s.VariantId == Guid.Empty) throw new AppException(400, "Choose the variant to adjust.");
            if (s.Delta == 0) throw new AppException(400, "Delta must not be zero");
        }
        return value;
    }

    private static void Check(object value, List<ValidationResult> results)
    {
        Validator.TryValidateObject(value, new ValidationContext(value), results, validateAllProperties: true);
        // Data annotations do not look inside lists, but a new product carries its variants.
        if (value is CreateProductRequest p)
            foreach (var v in p.Variants)
                Validator.TryValidateObject(v, new ValidationContext(v), results, validateAllProperties: true);
    }

    public static string Write(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);

    public static object Read(string kind, string json) =>
        JsonSerializer.Deserialize(json, TypeFor(kind), Options) ?? throw new InvalidOperationException("A stored change request has an empty payload.");
}
