using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace Ecom.Api.Common;

/// <summary>
/// Rewrites the framework's validation messages, which name CLR types ("System.Int32",
/// "Ecom.Api.Catalog.VariantInput") and internal parameter names ("The dto field is required."),
/// into short messages a shop owner can act on. The shape of the 400 response is unchanged.
/// </summary>
public static class FriendlyValidation
{
    public const string BodyMissing = "The request body is missing or empty.";

    private static readonly Regex Unmapped = new(@"The JSON property '(?<name>[^']+)' could not be mapped", RegexOptions.Compiled);
    private static readonly Regex Converted = new(@"converted to (?<type>[^\s]+?)\.(?:\s|$)", RegexOptions.Compiled);
    private static readonly Regex NullableOf = new(@"^System\.Nullable`1\[(.+)\]$", RegexOptions.Compiled);
    private static readonly Regex Between = new(@"^The field (?<name>\w+) must be between (?<min>-?\d+) and (?<max>-?\d+)\.?$", RegexOptions.Compiled);
    private static readonly Regex TooLong = new(@"^The field (?<name>\w+) must be a string(?: or array type)? with a maximum length of '?(?<max>\d+)'?\.?$", RegexOptions.Compiled);
    private static readonly Regex TooShort = new(@"^The field (?<name>\w+) must be a string(?: or array type)? with a minimum length of '?(?<min>\d+)'?\.?$", RegexOptions.Compiled);
    private static readonly Regex Required = new(@"^The (?<name>\S+) field is required\.?$", RegexOptions.Compiled);
    private static readonly Regex ClrName = new(@"\b(?:System|Microsoft|Ecom)(?:\.[A-Za-z_][A-Za-z0-9_]*(?:`\d+)?)+(?:\[[^\]]*\])?", RegexOptions.Compiled);
    private static readonly Regex Position = new(@"\s*\|\s*LineNumber:.*$", RegexOptions.Compiled);

    /// <summary>Builds the standard 400 body (<c>errors</c>: field to messages) with friendly messages.</summary>
    public static IActionResult Response(ActionContext ctx)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var entry in ctx.ModelState)
        {
            var state = entry.Value;
            if (state is null || state.Errors.Count == 0) continue;
            errors[entry.Key] = state.Errors
                .Select(e => Rewrite(entry.Key, e.ErrorMessage))
                .Distinct()
                .ToArray();
        }
        DropNoise(errors);
        var problem = new ValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest, Title = "One or more validation errors occurred." };
        return new BadRequestObjectResult(problem);
    }

    /// <summary>
    /// MVC also reports "The dto field is required." whenever the body fails to bind. Once the specific problem is
    /// known that line is noise (and would be shown first), so it is dropped; if it is the only error one copy stays.
    /// </summary>
    public static void DropNoise(Dictionary<string, string[]> errors)
    {
        var bodyKeys = errors.Where(e => e.Value.All(m => m == BodyMissing)).Select(e => e.Key).ToList();
        if (bodyKeys.Count == 0) return;
        var drop = errors.Count > bodyKeys.Count ? bodyKeys : bodyKeys.Skip(1).ToList();
        foreach (var k in drop) errors.Remove(k);
    }

    public static string Rewrite(string key, string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "The request is not valid.";

        var unmapped = Unmapped.Match(message);
        if (unmapped.Success) return $"Unknown field \"{unmapped.Groups["name"].Value}\".";

        if (message.StartsWith("The JSON value could not be converted to", StringComparison.Ordinal))
            return $"{FieldName(key)} must be {Expected(message)}.";

        var between = Between.Match(message);
        if (between.Success)
            return $"{Humanize(between.Groups["name"].Value)} must be between {Number(between.Groups["min"].Value)} and {Number(between.Groups["max"].Value)}.";

        var tooLong = TooLong.Match(message);
        if (tooLong.Success)
            return $"{Humanize(tooLong.Groups["name"].Value)} is too long (at most {Number(tooLong.Groups["max"].Value)} characters).";

        var tooShort = TooShort.Match(message);
        if (tooShort.Success)
            return $"{Humanize(tooShort.Groups["name"].Value)} is too short (at least {Number(tooShort.Groups["min"].Value)} characters).";

        var required = Required.Match(message);
        if (required.Success)
        {
            var name = required.Groups["name"].Value;
            // Parameter names such as "dto" or "request" mean the whole body is missing.
            if (name.Equals("dto", StringComparison.OrdinalIgnoreCase) || name.Equals("request", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("body", StringComparison.OrdinalIgnoreCase) || name.Equals("req", StringComparison.OrdinalIgnoreCase))
                return BodyMissing;
            return message;
        }

        if (message.StartsWith("A non-empty request body is required", StringComparison.Ordinal)) return BodyMissing;

        // The JSON parser's own wording ("'n' is an invalid start of a property name ... Path: $") is not for shop owners.
        if (key == "$" && message.Contains("Path: $", StringComparison.Ordinal)) return "The request body is not valid JSON.";

        // Anything else: keep the text but never show internal type names or JSON line positions.
        var cleaned = Position.Replace(message, "");
        return ClrName.Replace(cleaned, m => SimpleName(m.Value));
    }

    /// <summary>"PriceVnd" becomes "Price (VND)", "DiscountPercent" becomes "Discount percent".</summary>
    private static string Humanize(string name)
    {
        var vnd = name.EndsWith("Vnd", StringComparison.Ordinal);
        if (vnd) name = name[..^3];
        var words = Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ").ToLowerInvariant();
        if (words.Length == 0) return vnd ? "Amount (VND)" : "Value";
        words = char.ToUpperInvariant(words[0]) + words[1..];
        return vnd ? words + " (VND)" : words;
    }

    private static string Number(string digits) =>
        long.TryParse(digits, out var n) ? n.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture) : digits;

    private static string SimpleName(string clr)
    {
        var bracket = clr.IndexOf('[');
        if (bracket >= 0) clr = clr[..bracket];
        var last = clr[(clr.LastIndexOf('.') + 1)..];
        var tick = last.IndexOf('`');
        return tick >= 0 ? last[..tick] : last;
    }

    /// <summary>"$.items[0].quantity" becomes "quantity".</summary>
    private static string FieldName(string key)
    {
        var last = key[(key.LastIndexOf('.') + 1)..];
        var bracket = last.IndexOf('[');
        if (bracket >= 0) last = last[..bracket];
        last = last.Trim('$');
        return string.IsNullOrEmpty(last) ? "This value" : last[..1].ToUpperInvariant() + last[1..];
    }

    private static string Expected(string message)
    {
        var m = Converted.Match(message);
        if (!m.Success) return "a valid value";
        var type = m.Groups["type"].Value;
        var inner = NullableOf.Match(type);          // int? is reported as System.Nullable`1[System.Int32]
        if (inner.Success) type = inner.Groups[1].Value;
        // Only framework scalar types are named; domain enums and DTOs become "one of the allowed values".
        if (!type.StartsWith("System.", StringComparison.Ordinal)) return "one of the allowed values";
        var simple = SimpleName(type);
        return simple switch
        {
            "Guid" => "a valid id",
            "DateTime" or "DateTimeOffset" or "DateOnly" or "TimeOnly" => "a valid date",
            "Boolean" => "true or false",
            "String" => "text",
            "Decimal" or "Double" or "Single" => "a number",
            "Int16" or "Int32" or "Int64" or "UInt16" or "UInt32" or "UInt64" or "Byte" or "SByte" => "a whole number",
            _ => "a valid value",
        };
    }
}
