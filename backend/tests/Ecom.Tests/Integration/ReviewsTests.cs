using System.Collections.Concurrent;
using Ecom.Api.Common;
using Ecom.Api.Market;
using Ecom.Api.Reviews;
using Ecom.Api.Storage;
using Ecom.Domain;
using Ecom.Infrastructure;
using Ecom.Tests.Unit;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>
/// Star ratings and comments against a real database (skipped unless ECOM_TEST_APP_CS is set): who may review, the photo and video
/// rules, hiding, the averages, and the seller facts (business name, delivered orders) that cards show. Files go to memory.
/// </summary>
public sealed class ReviewsTests : IAsyncLifetime
{
    private sealed class MemoryFiles : IFileStore
    {
        public readonly ConcurrentDictionary<string, byte[]> Items = new();
        public async Task<string> SaveAsync(string folder, string extension, Stream content, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            var key = $"{folder}/{Guid.NewGuid():N}{extension}";
            Items[key] = ms.ToArray();
            return key;
        }
        public Task<Stream?> OpenAsync(string key, CancellationToken ct) =>
            Task.FromResult<Stream?>(Items.TryGetValue(key, out var b) ? new MemoryStream(b) : null);
        public Task DeleteAsync(string key, CancellationToken ct) { Items.TryRemove(key, out _); return Task.CompletedTask; }
    }

    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly MemoryFiles _files = new();
    private readonly ReviewsService _svc;
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10];
    private readonly Guid _tenant = Guid.NewGuid(), _staff = Guid.NewGuid();
    private Guid _userA, _userB, _product, _lineDelivered, _lineDelivered2, _linePending;
    private string _storeSlug = "", _productSlug = "";

    public ReviewsTests() => _svc = new ReviewsService(_db, _files, new StoreResolver(_db));

    private async Task<Guid> NewUserAsync() =>
        await _db.UnscopedAsync(ctx =>
        {
            var u = new User { Email = $"rev-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.Customer };
            ctx.Users.Add(u);
            return Task.FromResult(u.Id);
        });

    public async Task InitializeAsync()
    {
        _storeSlug = $"r{_tag}";
        _userA = await NewUserAsync();
        _userB = await NewUserAsync();
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = _storeSlug, Name = "Cửa hàng Thử", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        await _db.InTenantAsync(_tenant, ctx =>
        {
            ctx.CompanyProfiles.Add(new CompanyProfile { TenantId = _tenant, BusinessType = BusinessType.Enterprise, LegalName = "Công ty TNHH Thử Nghiệm", BrandName = "Thử Brand", TaxCode = "T" + _tag });
            var cat = new Category { TenantId = _tenant, Name = "Áo nam", Slug = "ao-nam" };
            ctx.Categories.Add(cat);
            var product = new Product
            {
                TenantId = _tenant, CategoryId = cat.Id, Name = $"Áo thử {_tag}", Slug = $"ao-thu-{_tag}", Status = ProductStatus.Active,
                Description = string.Join(" ", Enumerable.Repeat("Chất liệu cotton mềm mại thoáng mát.", 12)),
            };
            var variant = new Variant { TenantId = _tenant, Sku = $"S-{_tag}", Name = "M", PriceVnd = 100_000 };
            product.Variants.Add(variant);
            ctx.Products.Add(product);
            _product = product.Id;
            _productSlug = product.Slug;

            var accountA = new CustomerAccount { TenantId = _tenant, UserId = _userA, FullName = "Nguyen Van An" };
            var accountB = new CustomerAccount { TenantId = _tenant, UserId = _userB, FullName = "Tran Thi Binh" };
            ctx.CustomerAccounts.AddRange(accountA, accountB);

            Order MakeOrder(string suffix, CustomerAccount who, OrderStatus status, out Guid lineId)
            {
                var o = new Order { TenantId = _tenant, Number = $"OD-{_tag}-{suffix}", CustomerAccountId = who.Id, Status = status, ShipName = who.FullName, ShipPhone = "0901234567", ShipAddress = "1 Nguyen Hue" };
                var line = new OrderItem { TenantId = _tenant, OrderId = o.Id, VariantId = variant.Id, ProductName = product.Name, VariantName = "M", Sku = variant.Sku, UnitPriceVnd = 100_000, Quantity = 1, LineTotalVnd = 100_000 };
                o.Items.Add(line);
                ctx.Orders.Add(o);
                lineId = line.Id;
                return o;
            }
            MakeOrder("1", accountA, OrderStatus.Delivered, out _lineDelivered);
            MakeOrder("2", accountA, OrderStatus.Delivered, out _lineDelivered2);
            MakeOrder("3", accountA, OrderStatus.Pending, out _linePending);
            return Task.FromResult(true);
        });
    }

    public async Task DisposeAsync()
    {
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.ReviewMedia.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.ProductReviews.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.OrderItems.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Orders.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Variants.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Products.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Categories.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CustomerAccounts.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CompanyProfiles.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync();
            return true;
        });
        await _db.UnscopedAsync(async ctx => { await ctx.Users.Where(u => u.Id == _userA || u.Id == _userB).ExecuteDeleteAsync(); return true; });
    }

    private static IFormFile Upload(byte[] bytes, string name = "f.bin") => new FormFile(new MemoryStream(bytes), 0, bytes.Length, "files", name);
    private static byte[] Photo(int extra = 10) => Mp4Builder.Jpeg.Concat(new byte[extra]).ToArray();

    private CreateReviewRequest Review(Guid line, int rating, string? comment = null, params IFormFile[] files) =>
        new() { OrderItemId = line, Rating = rating, Comment = comment, Files = files.ToList() };

    private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<AppException>(action)).Status;

    [IntegrationFact]
    public async Task Only_a_delivered_order_line_of_the_shopper_can_be_reviewed()
    {
        Assert.Equal(409, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_linePending, 5), default)));           // not delivered yet
        Assert.Equal(404, await StatusOf(() => _svc.CreateAsync(_tenant, _userB, Review(_lineDelivered, 5), default)));          // someone else's order
        Assert.Equal(404, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(Guid.NewGuid(), 5), default)));          // no such line
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 6), default)));          // stars are 1 to 5
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 0), default)));
        var state = await _svc.MineAsync(_tenant, _userA, _productSlug, default);
        Assert.Equal(2, state.Reviewable.Count);                                                                                  // the pending order's line is not offered
        Assert.DoesNotContain(state.Reviewable, r => r.OrderItemId == _linePending);
        Assert.Empty(state.Mine);
    }

    [IntegrationFact]
    public async Task A_line_is_reviewed_once_and_the_review_shows_publicly_with_a_masked_name()
    {
        var made = await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 4, "  Vải đẹp, giao nhanh  ", Upload(Photo()), Upload(Photo(20))), default);
        Assert.Equal(2, made.Media.Count);
        Assert.All(made.Media, m => Assert.Equal("image", m.Kind));
        Assert.Equal("N*** An", made.Author);
        Assert.Equal("Vải đẹp, giao nhanh", made.Comment);
        Assert.Equal(2, _files.Items.Count);

        Assert.Equal(409, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 5, null, Upload(Photo())), default)));
        Assert.Equal(2, _files.Items.Count);                                              // the refused attempt left no file behind

        var page = await _svc.ListAsync(_storeSlug, _productSlug, null, null, null, default);
        Assert.Equal(1, page.Summary.Count);
        Assert.Equal(4.0, page.Summary.Average);
        Assert.Equal(new[] { 0, 0, 0, 1, 0 }, page.Summary.Histogram);
        Assert.Single(page.Items);
        Assert.Equal("M", page.Items[0].Variant);

        var state = await _svc.MineAsync(_tenant, _userA, _productSlug, default);
        Assert.Single(state.Reviewable);
        Assert.Equal(_lineDelivered2, state.Reviewable[0].OrderItemId);
        Assert.Single(state.Mine);

        var (content, type) = await _svc.OpenPublicAsync(_storeSlug, made.Media[0].Id, default);
        await using (content) Assert.Equal("image/jpeg", type);
    }

    [IntegrationFact]
    public async Task Photos_or_one_short_video_are_accepted_and_everything_else_is_refused()
    {
        var seven = Enumerable.Range(0, 7).Select(i => Upload(Photo(i))).ToArray();
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, null, seven), default)));
        var six = Enumerable.Range(0, 6).Select(i => Upload(Photo(i))).ToArray();       // six is the limit and fine; checked at the end on another line

        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, null, Upload(Mp4Builder.Create(20))), default)));            // too long
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, null, Upload(Mp4Builder.Create(8)), Upload(Photo())), default))); // video and photo
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, null, Upload(Mp4Builder.Create(8)), Upload(Mp4Builder.Create(8))), default))); // two videos
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, null, Upload("not an image at all".Select(c => (byte)c).ToArray(), "x.jpg")), default)));
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, null, Upload(Mp4Builder.FakeHeic())), default)));              // a picture in a video container
        Assert.Equal(400, await StatusOf(() => _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, null, Upload(Photo().Concat(new byte[3 * 1024 * 1024]).ToArray())), default))); // over 3 MB
        Assert.Empty(_files.Items);

        var video = await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, "Có video", Upload(Mp4Builder.Create(14.9))), default);
        Assert.Single(video.Media);
        Assert.Equal("video", video.Media[0].Kind);
        var (content, type) = await _svc.OpenPublicAsync(_storeSlug, video.Media[0].Id, default);
        await using (content) Assert.Equal("video/mp4", type);

        await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 5, "Sáu ảnh", six), default);
        Assert.Equal(7, _files.Items.Count);
    }

    [IntegrationFact]
    public async Task A_hidden_review_leaves_the_page_the_average_and_the_public_file_and_the_store_can_answer()
    {
        var low = await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 2, "Tạm được", Upload(Photo())), default);
        await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 5, "Rất tốt"), default);
        var both = await _svc.ListAsync(_storeSlug, _productSlug, null, null, null, default);
        Assert.Equal(3.5, both.Summary.Average);
        Assert.Equal(2, both.Summary.Count);

        var onlyFive = await _svc.ListAsync(_storeSlug, _productSlug, 5, null, null, default);
        Assert.Single(onlyFive.Items);
        Assert.Equal(2, onlyFive.Summary.Count);                                          // the summary always covers every star level

        await _svc.ReplyAsync(_tenant, _staff, low.Id, "  Cảm ơn bạn, shop sẽ cải thiện.  ", default);
        await _svc.SetHiddenAsync(_tenant, _staff, low.Id, true, default);

        var after = await _svc.ListAsync(_storeSlug, _productSlug, null, null, null, default);
        Assert.Equal(1, after.Summary.Count);
        Assert.Equal(5.0, after.Summary.Average);
        Assert.DoesNotContain(after.Items, i => i.Id == low.Id);
        Assert.Equal(404, await StatusOf(() => _svc.OpenPublicAsync(_storeSlug, low.Media[0].Id, default)));

        var staff = await _svc.ListForStaffAsync(_tenant, null, null, null, null, null, default);
        var row = staff.Items.Single(r => r.Id == low.Id);
        Assert.Equal(ReviewStatus.Hidden, row.Status);
        Assert.Equal("Cảm ơn bạn, shop sẽ cải thiện.", row.ReplyText);
        Assert.Equal("Nguyen Van An", row.Customer);
        var (content, _) = await _svc.OpenForStaffAsync(_tenant, low.Media[0].Id, default);   // the store can still see it
        await content.DisposeAsync();
        Assert.Single((await _svc.ListForStaffAsync(_tenant, ReviewStatus.Visible, null, null, null, null, default)).Items);
        Assert.Single((await _svc.ListForStaffAsync(_tenant, null, null, true, null, null, default)).Items);   // still waiting for an answer: the 5-star one

        await _svc.SetHiddenAsync(_tenant, _staff, low.Id, false, default);
        Assert.Equal(2, (await _svc.ListAsync(_storeSlug, _productSlug, null, null, null, default)).Summary.Count);
    }

    [IntegrationFact]
    public async Task A_shopper_can_remove_only_their_own_review_and_its_files_go_with_it()
    {
        var made = await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 3, null, Upload(Photo())), default);
        Assert.Equal(404, await StatusOf(() => _svc.DeleteMineAsync(_tenant, _userB, made.Id, default)));
        Assert.Single(_files.Items);
        await _svc.DeleteMineAsync(_tenant, _userA, made.Id, default);
        Assert.Empty(_files.Items);
        Assert.Equal(0, (await _svc.ListAsync(_storeSlug, _productSlug, null, null, null, default)).Summary.Count);
        // the line can be reviewed again after its review was removed
        await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 5), default);
    }

    [IntegrationFact]
    public async Task The_store_profile_and_marketplace_cards_name_the_seller_and_count_delivered_orders()
    {
        var profile = await _svc.StoreProfileAsync(_storeSlug, default);
        Assert.Equal(2, profile.OrdersSold);                                              // two delivered orders; the pending one does not count
        Assert.Equal("Công ty TNHH Thử Nghiệm", profile.LegalName);
        Assert.Equal("Thử Brand", profile.Brand);
        Assert.Equal("Cửa hàng Thử", profile.Name);

        await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered, 5), default);
        await _svc.CreateAsync(_tenant, _userA, Review(_lineDelivered2, 4), default);

        var page = await new MarketService(_db).ProductsAsync(_tag, null, null, 1, 10, default);
        var card = Assert.Single(page.Items);
        Assert.Equal("Cửa hàng Thử", card.StoreName);
        Assert.Equal("Thử Brand", card.Brand);
        Assert.Equal("Công ty TNHH Thử Nghiệm", card.LegalName);
        Assert.Equal(2, card.StoreOrdersSold);
        Assert.Equal(4.5, card.Rating);
        Assert.Equal(2, card.ReviewCount);
        Assert.NotNull(card.Snippet);
        Assert.True(card.Snippet!.Length <= 141, "the description is cut to a short snippet");
        Assert.EndsWith("…", card.Snippet);

        var stores = await new MarketService(_db).StoresAsync(default);
        Assert.Equal(2, stores.Single(s => s.Slug == _storeSlug).OrdersSold);
    }
}
