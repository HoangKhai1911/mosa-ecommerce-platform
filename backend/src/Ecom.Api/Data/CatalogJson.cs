using System.Text.Json;

namespace Ecom.Api.Data;

/// <summary>
/// Reads a business's product catalog from JSON and flattens it into the same table the CSV import uses,
/// so one set of validation rules covers both. Format:
/// { "products": [ { "name", "description?", "status?", "category?", "variants": [ { "sku", "name", "priceVnd", "compareAtPriceVnd?", "weightGrams?", "stock?" } ] } ] }
/// "category" is the name or slug of one of the platform's fixed categories; a product without a valid one is saved but not listed on the marketplace.
/// </summary>
public static class CatalogJson
{
    public sealed record Parsed(List<List<string>>? Table, Dictionary<string, int> Stock, ImportError? Error);

    private static Parsed Bad(int row, string msg) => new(null, new(), new ImportError(row, msg));

    public static Parsed Parse(string json, string[] header)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 }); }
        catch (JsonException e) { return Bad(1, "Not valid JSON: " + e.Message); }
        using (doc)
        {
            var root = doc.RootElement;
            JsonElement list;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("products", out var p) && p.ValueKind == JsonValueKind.Array) list = p;
            else if (root.ValueKind == JsonValueKind.Array) list = root;
            else return Bad(1, "Expected an object with a \"products\" array");

            var withCategory = header.Contains("category");
            var table = new List<List<string>> { header.ToList() };
            var stock = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var n = 0;
            foreach (var item in list.EnumerateArray())
            {
                n++;
                if (item.ValueKind != JsonValueKind.Object) return Bad(table.Count + 1, $"products[{n}] must be an object");
                var name = Str(item, "name");
                if (!item.TryGetProperty("variants", out var vs) || vs.ValueKind != JsonValueKind.Array || vs.GetArrayLength() == 0)
                    return Bad(table.Count + 1, $"products[{n}] \"{name}\" needs a non-empty \"variants\" array");
                foreach (var v in vs.EnumerateArray())
                {
                    var row = table.Count + 1;
                    if (v.ValueKind != JsonValueKind.Object) return Bad(row, $"A variant of products[{n}] must be an object");
                    var sku = Str(v, "sku");
                    if (v.TryGetProperty("stock", out var st) && st.ValueKind != JsonValueKind.Null)
                    {
                        if (st.ValueKind != JsonValueKind.Number || !st.TryGetInt32(out var q) || q < 0 || q > 10_000_000) return Bad(row, "stock must be a whole number between 0 and 10000000");
                        if (sku.Length > 0) stock[sku] = q;
                    }
                    var line = new List<string>
                    {
                        name, Str(item, "description"), Str(item, "status"), sku, Str(v, "name"),
                        Num(v, "priceVnd"), Num(v, "compareAtPriceVnd"), Num(v, "weightGrams"),
                    };
                    if (withCategory) line.Add(Str(item, "category")); // last column, only when the caller's header has it
                    table.Add(line);
                    if (table.Count - 1 > DataService.MaxImportRows) return Bad(1, $"At most {DataService.MaxImportRows} variants per import");
                }
            }
            if (table.Count == 1) return Bad(1, "The catalog has no products");
            return new Parsed(table, stock, null);
        }
    }

    private static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // Numbers are passed on as text so the shared validation decides what is acceptable; a non-number becomes text that fails there.
    private static string Num(JsonElement e, string key)
    {
        if (!e.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null) return "";
        return v.ValueKind == JsonValueKind.Number ? v.GetRawText() : v.ToString();
    }
}
