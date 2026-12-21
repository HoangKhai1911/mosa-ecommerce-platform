namespace Ecom.Domain;

/// <summary>Visible reviews are public. A store can hide one (spam, abuse); it then disappears from the product and from the averages.</summary>
public enum ReviewStatus { Visible, Hidden }
public enum ReviewMediaKind { Image, Video }

/// <summary>
/// A shopper's star rating and comment on a product they received. One review per purchased order line, so only a delivered
/// order can be reviewed and a line cannot be reviewed twice (unique index on OrderItemId).
/// </summary>
public class ProductReview
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ProductId { get; set; }
    public Guid OrderItemId { get; set; }
    public Guid CustomerAccountId { get; set; }
    /// <summary>1 to 5 stars (also enforced by a CHECK constraint).</summary>
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public ReviewStatus Status { get; set; } = ReviewStatus.Visible;
    /// <summary>The store's public answer to the review.</summary>
    public string? ReplyText { get; set; }
    public DateTime? RepliedAt { get; set; }
    public Guid? RepliedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A photo (up to 6 per review) or one short video (at most 15 seconds) attached to a review. The file lives in the file store.</summary>
public class ReviewMedia
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ReviewId { get; set; }
    public ReviewMediaKind Kind { get; set; }
    public string FileKey { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int SizeBytes { get; set; }
    /// <summary>Length of a video in milliseconds (read from the file itself, not trusted from the browser).</summary>
    public int? DurationMs { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
