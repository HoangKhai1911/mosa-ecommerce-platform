using System.ComponentModel.DataAnnotations;
using Ecom.Domain;

namespace Ecom.Api.Catalog;

public sealed class CreateCategoryRequest
{
    [Required, MinLength(1), MaxLength(120)] public string Name { get; init; } = "";
    public Guid? ParentId { get; init; }
    public int SortOrder { get; init; }
}

public sealed class UpdateCategoryRequest
{
    [MinLength(1), MaxLength(120)] public string? Name { get; init; }
    public int? SortOrder { get; init; }
    public bool? IsActive { get; init; }
}

public sealed class VariantInput : IValidatableObject
{
    [Required, RegularExpression(@"^[A-Za-z0-9._-]{1,64}$", ErrorMessage = "SKU: letters, digits, . _ -")] public string Sku { get; init; } = "";
    [Required, MinLength(1), MaxLength(200)] public string Name { get; init; } = "";
    [Range(0, 100_000_000_000)] public long PriceVnd { get; init; }
    [Range(0, 100_000_000_000)] public long? CompareAtPriceVnd { get; init; }
    [Range(0, 1_000_000)] public int WeightGrams { get; init; }

    /// <summary>A compare-at ("was") price only makes sense when it is higher than the selling price.</summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (CompareAtPriceVnd is > 0 and var cmp && cmp <= PriceVnd)
            yield return new ValidationResult("The compare-at price must be higher than the price, or left empty.", new[] { nameof(CompareAtPriceVnd) });
    }
}

public sealed class CreateProductRequest
{
    [Required, MinLength(1), MaxLength(200)] public string Name { get; init; } = "";
    [MaxLength(8000)] public string? Description { get; init; }
    public Guid? CategoryId { get; init; }
    public ProductStatus Status { get; init; } = ProductStatus.Draft;
    [Required, MinLength(1), MaxLength(100)] public List<VariantInput> Variants { get; init; } = new();
}

public sealed class UpdateProductRequest
{
    [MinLength(1), MaxLength(200)] public string? Name { get; init; }
    [MaxLength(8000)] public string? Description { get; init; }
    public Guid? CategoryId { get; init; }
    public ProductStatus? Status { get; init; }
}

public sealed class UpdateVariantRequest : IValidatableObject
{
    [MinLength(1), MaxLength(200)] public string? Name { get; init; }
    [Range(0, 100_000_000_000)] public long? PriceVnd { get; init; }
    [Range(0, 100_000_000_000)] public long? CompareAtPriceVnd { get; init; }
    [Range(0, 1_000_000)] public int? WeightGrams { get; init; }
    public bool? IsActive { get; init; }

    /// <summary>When both prices are sent together the check is made here; a lone compare-at is checked against the stored price in the service.</summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (PriceVnd is { } price && CompareAtPriceVnd is > 0 and var cmp && cmp <= price)
            yield return new ValidationResult("The compare-at price must be higher than the price, or left empty.", new[] { nameof(CompareAtPriceVnd) });
    }
}

public sealed record VariantDto(Guid Id, string Sku, string Name, long PriceVnd, long? CompareAtPriceVnd, int WeightGrams, bool IsActive);
public sealed record ProductDto(Guid Id, string Slug, string Name, string? Description, Guid? CategoryId, ProductStatus Status, IReadOnlyList<VariantDto> Variants);
public sealed record ProductRow(Guid Id, string Slug, string Name, ProductStatus Status, int VariantCount, long? MinPriceVnd);
public sealed record CategoryDto(Guid Id, Guid? ParentId, string Name, string Slug, int SortOrder, bool IsActive);
