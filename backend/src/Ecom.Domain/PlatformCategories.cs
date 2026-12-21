namespace Ecom.Domain;

/// <summary>One of the product categories every store on the platform must use.</summary>
public sealed record PlatformCategory(string Slug, string Name, string Group, int Order);

/// <summary>
/// The fixed product categories of the whole marketplace. Stores cannot invent their own: a category is created from this
/// list only, and the public marketplace shows a product only when it sits in one of these categories. Food and drink
/// for immediate consumption are deliberately absent because the platform sells goods that can be shipped and kept.
/// </summary>
public static class PlatformCategories
{
    public static readonly IReadOnlyList<PlatformCategory> All = Build();

    /// <summary>Slugs of <see cref="All"/>, for queries (<c>SlugList.Contains(x)</c> becomes IN (...)). Do not modify it.</summary>
    public static readonly List<string> SlugList = All.Select(c => c.Slug).ToList();

    private static readonly Dictionary<string, PlatformCategory> ByKey = BuildIndex();

    /// <summary>Finds a category by its slug or its name, ignoring case and Vietnamese accents. Null when it is not on the list.</summary>
    public static PlatformCategory? Find(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var key = Slugs.From(text.Trim(), 90);
        return key.Length == 0 ? null : ByKey.GetValueOrDefault(key);
    }

    /// <summary>The platform's name for a slug, or null when the slug is not on the list.</summary>
    public static string? NameOf(string? slug) => slug is null ? null : Find(slug)?.Name;

    public static bool IsPlatformSlug(string? slug) => slug is not null && Find(slug) is { } c && c.Slug == slug;

    private static IReadOnlyList<PlatformCategory> Build()
    {
        var rows = new (string Slug, string Name, string Group)[]
        {
            ("dien-thoai", "Điện thoại", "Điện tử & công nghệ"),
            ("may-tinh-bang", "Máy tính bảng", "Điện tử & công nghệ"),
            ("laptop", "Laptop", "Điện tử & công nghệ"),
            ("phu-kien-dien-thoai", "Phụ kiện điện thoại", "Điện tử & công nghệ"),
            ("do-dien-tu", "Đồ điện tử", "Điện tử & công nghệ"),

            ("gia-dung", "Đồ gia dụng", "Nhà cửa & đời sống"),
            ("dung-cu-nha-bep", "Dụng cụ nhà bếp", "Nhà cửa & đời sống"),
            ("noi-that-va-trang-tri", "Nội thất & trang trí", "Nhà cửa & đời sống"),
            ("tranh-va-poster", "Tranh & poster", "Nhà cửa & đời sống"),

            ("ao-nam", "Áo nam", "Thời trang"),
            ("quan-nam", "Quần nam", "Thời trang"),
            ("ao-nu", "Áo nữ", "Thời trang"),
            ("quan-nu", "Quần nữ", "Thời trang"),
            ("vay-dam", "Váy đầm", "Thời trang"),
            ("giay-dep", "Giày dép", "Thời trang"),
            ("tui-xach", "Túi xách & ví", "Thời trang"),
            ("dong-ho", "Đồng hồ", "Thời trang"),
            ("trang-suc", "Trang sức", "Thời trang"),
            ("kinh-mat", "Kính mắt", "Thời trang"),

            ("my-pham-lam-dep", "Mỹ phẩm & làm đẹp", "Làm đẹp & sức khỏe"),
            ("nuoc-hoa", "Nước hoa", "Làm đẹp & sức khỏe"),
            ("suc-khoe-cham-soc-ca-nhan", "Sức khỏe & chăm sóc cá nhân", "Làm đẹp & sức khỏe"),

            ("me-be", "Mẹ & bé", "Mẹ bé, đồ chơi & thể thao"),
            ("do-choi", "Đồ chơi", "Mẹ bé, đồ chơi & thể thao"),
            ("the-thao-da-ngoai", "Thể thao & dã ngoại", "Mẹ bé, đồ chơi & thể thao"),

            ("sach-van-hoc", "Sách văn học", "Sách & văn phòng phẩm"),
            ("sach-kinh-te-ky-nang", "Sách kinh tế & kỹ năng", "Sách & văn phòng phẩm"),
            ("sach-khoa-hoc-lich-su", "Sách khoa học & lịch sử", "Sách & văn phòng phẩm"),
            ("sach-thieu-nhi", "Sách thiếu nhi", "Sách & văn phòng phẩm"),
            ("sach-nghe-thuat-doi-song", "Sách nghệ thuật & đời sống", "Sách & văn phòng phẩm"),
            ("van-phong-pham", "Văn phòng phẩm", "Sách & văn phòng phẩm"),

            ("vali-du-lich", "Vali & du lịch", "Khác"),
            ("xe-co", "Xe cộ & phụ tùng", "Khác"),
            ("thu-cung", "Đồ cho thú cưng", "Khác"),
            ("qua-tang", "Quà tặng", "Khác"),
        };
        return rows.Select((r, i) => new PlatformCategory(r.Slug, r.Name, r.Group, (i + 1) * 10)).ToList();
    }

    private static Dictionary<string, PlatformCategory> BuildIndex()
    {
        var map = new Dictionary<string, PlatformCategory>(StringComparer.Ordinal);
        foreach (var c in All)
        {
            map.TryAdd(Slugs.From(c.Slug, 90), c);
            map.TryAdd(Slugs.From(c.Name, 90), c); // "Túi xách & ví" is also found as "tui xach vi"
        }
        return map;
    }
}
