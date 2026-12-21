using Ecom.Api.Common;
using Xunit;

namespace Ecom.Tests.Unit;

public class FriendlyValidationTests
{
    [Fact]
    public void A_wrong_number_names_the_field_and_not_the_clr_type()
    {
        var message = FriendlyValidation.Rewrite("$.delta",
            "The JSON value could not be converted to System.Int32. Path: $.delta | LineNumber: 0 | BytePositionInLine: 14.");
        Assert.Equal("Delta must be a whole number.", message);
    }

    [Fact]
    public void An_optional_number_is_unwrapped_from_nullable()
    {
        var message = FriendlyValidation.Rewrite("$.maxDiscountVnd",
            "The JSON value could not be converted to System.Nullable`1[System.Int64]. Path: $.maxDiscountVnd | LineNumber: 0 | BytePositionInLine: 20.");
        Assert.Equal("MaxDiscountVnd must be a whole number.", message);
    }

    [Fact]
    public void An_unknown_field_is_reported_without_the_dotnet_type()
    {
        var message = FriendlyValidation.Rewrite("$.displayName",
            "The JSON property 'displayName' could not be mapped to any .NET member contained in type 'Ecom.Api.Catalog.CreateCategoryRequest'.");
        Assert.Equal("Unknown field \"displayName\".", message);
        Assert.DoesNotContain("Ecom.", message);
    }

    [Fact]
    public void A_missing_body_is_not_reported_as_a_dto_field()
    {
        Assert.Equal("The request body is missing or empty.", FriendlyValidation.Rewrite("dto", "The dto field is required."));
    }

    [Fact]
    public void A_range_message_uses_a_readable_name_and_thousand_separators()
    {
        Assert.Equal("Price (VND) must be between 0 and 100,000,000,000.",
            FriendlyValidation.Rewrite("PriceVnd", "The field PriceVnd must be between 0 and 100000000000."));
        Assert.Equal("Discount percent must be between 0 and 30.",
            FriendlyValidation.Rewrite("DiscountPercent", "The field DiscountPercent must be between 0 and 30."));
    }

    [Fact]
    public void Length_messages_say_how_many_characters_are_allowed()
    {
        Assert.Equal("Csv is too long (at most 2,000,000 characters).",
            FriendlyValidation.Rewrite("Csv", "The field Csv must be a string or array type with a maximum length of '2000000'."));
        Assert.Equal("Name is too long (at most 120 characters).",
            FriendlyValidation.Rewrite("Name", "The field Name must be a string with a maximum length of 120."));
        Assert.Equal("Password is too short (at least 12 characters).",
            FriendlyValidation.Rewrite("Password", "The field Password must be a string or array type with a minimum length of '12'."));
    }

    [Fact]
    public void The_body_missing_line_is_dropped_when_a_specific_error_exists()
    {
        var errors = new Dictionary<string, string[]>
        {
            ["dto"] = new[] { FriendlyValidation.BodyMissing },
            ["$.delta"] = new[] { "Delta must be a whole number." },
        };
        FriendlyValidation.DropNoise(errors);
        Assert.Single(errors);
        Assert.True(errors.ContainsKey("$.delta"));
    }

    [Fact]
    public void An_empty_body_keeps_a_single_message()
    {
        var errors = new Dictionary<string, string[]>
        {
            [""] = new[] { FriendlyValidation.BodyMissing },
            ["dto"] = new[] { FriendlyValidation.BodyMissing },
        };
        FriendlyValidation.DropNoise(errors);
        Assert.Single(errors);
    }

    [Fact]
    public void Broken_json_is_not_shown_as_the_parsers_message()
    {
        Assert.Equal("The request body is not valid JSON.",
            FriendlyValidation.Rewrite("$", "'n' is an invalid start of a property name. Expected a '\"'. Path: $ | LineNumber: 0 | BytePositionInLine: 1."));
    }

    [Fact]
    public void Ordinary_messages_are_left_alone()
    {
        Assert.Equal("The Name field is required.", FriendlyValidation.Rewrite("Name", "The Name field is required."));
        Assert.Equal("Choose at least one permission for the role.", FriendlyValidation.Rewrite("Permissions", "Choose at least one permission for the role."));
    }

    [Fact]
    public void Leftover_clr_names_are_shortened()
    {
        var message = FriendlyValidation.Rewrite("x", "Cannot use System.Guid with Ecom.Domain.OrderStatus");
        Assert.DoesNotContain("System.", message);
        Assert.DoesNotContain("Ecom.", message);
    }
}
