using Ecom.Api.Care;
using Ecom.Api.Common;
using Ecom.Api.Delivery;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecom.Tests.Integration;

/// <summary>Delivery zones and complaints against a real database. Skipped unless ECOM_TEST_APP_CS is set.</summary>
public sealed class DeliveryComplaintsTests : IAsyncLifetime
{
    private readonly ITenantDb _db = TestSupport.CreateDb();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _staff = Guid.NewGuid();
    private Guid _user;
    private readonly DeliveryService _delivery;
    private readonly ComplaintsService _complaints;
    private const string OrderNumber = "OD261201-TEST1";

    public DeliveryComplaintsTests()
    {
        _delivery = new DeliveryService(_db);
        _complaints = new ComplaintsService(_db);
    }

    public async Task InitializeAsync()
    {
        _user = await _db.UnscopedAsync(ctx =>
        {
            var u = new User { Email = $"care-{Guid.NewGuid():N}@example.test", PasswordHash = "x", UserType = UserType.Customer };
            ctx.Users.Add(u);
            return Task.FromResult(u.Id);
        });
        await _db.InSystemAsync(ctx =>
        {
            ctx.Tenants.Add(new Tenant { Id = _tenant, Slug = $"d{_tenant:N}"[..20], Name = "Care test", Status = TenantStatus.Active });
            return Task.FromResult(true);
        });
        await _db.InTenantAsync(_tenant, ctx =>
        {
            var account = new CustomerAccount { TenantId = _tenant, UserId = _user, FullName = "Nguyen Care", Phone = "0901234567" };
            ctx.CustomerAccounts.Add(account);
            ctx.Orders.Add(new Order
            {
                TenantId = _tenant, Number = OrderNumber, CustomerAccountId = account.Id, ShipName = "Nguyen Care",
                ShipPhone = "0901234567", ShipAddress = "5 Nguyen Hue, Ho Chi Minh",
            });
            return Task.FromResult(true);
        });
    }

    public async Task DisposeAsync()
    {
        await _db.InSystemAsync(async ctx =>
        {
            await ctx.Complaints.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.DeliveryZones.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Orders.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.CustomerAccounts.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.StoreSettings.Where(x => x.TenantId == _tenant).ExecuteDeleteAsync();
            await ctx.Tenants.Where(x => x.Id == _tenant).ExecuteDeleteAsync();
            return true;
        });
        await _db.UnscopedAsync(async ctx => { await ctx.Users.Where(u => u.Id == _user).ExecuteDeleteAsync(); return true; });
    }

    private static DeliveryZoneRequest Zone(string name, string keywords, int min, int max, int order = 0) =>
        new() { Name = name, Keywords = keywords, MinDays = min, MaxDays = max, SortOrder = order };

    [IntegrationFact]
    public async Task Zones_and_the_cut_off_are_saved_and_used_for_estimates()
    {
        var empty = await _delivery.EstimateAsync(_tenant, "Ho Chi Minh", DateTime.UtcNow, default);
        Assert.False(empty.Configured);

        await _delivery.SaveSettingsAsync(_tenant, _staff, new DeliverySettingsRequest { CutoffHour = 15, Window = "Giao 8h-20h hằng ngày" }, default);
        var hcm = await _delivery.CreateZoneAsync(_tenant, _staff, Zone("Nội thành TP.HCM", "Hồ Chí Minh, HCM,  Hồ Chí Minh", 1, 2, 1), default);
        var rest = await _delivery.CreateZoneAsync(_tenant, _staff, Zone("Toàn quốc", "*", 3, 5, 100), default);
        Assert.Equal("Hồ Chí Minh, HCM", hcm.Keywords);                 // trimmed and de-duplicated

        var config = await _delivery.GetAsync(_tenant, default);
        Assert.Equal(15, config.CutoffHour);
        Assert.Equal("Giao 8h-20h hằng ngày", config.Window);
        Assert.Equal(new[] { "Nội thành TP.HCM", "Toàn quốc" }, config.Zones.Select(z => z.Name).ToArray());

        var morning = new DateTime(2026, 12, 1, 2, 0, 0, DateTimeKind.Utc);       // 09:00 in Vietnam
        var local = await _delivery.EstimateAsync(_tenant, "5 Nguyen Hue, Ho Chi Minh", morning, default);
        Assert.True(local.Serviceable);
        Assert.Equal("Nội thành TP.HCM", local.Zone);
        Assert.Equal(new DateOnly(2026, 12, 2), local.Earliest);
        Assert.Equal(new DateOnly(2026, 12, 3), local.Latest);

        var far = await _delivery.EstimateAsync(_tenant, "Can Tho", morning, default);
        Assert.Equal("Toàn quốc", far.Zone);
        Assert.Equal(new DateOnly(2026, 12, 4), far.Earliest);

        await _delivery.DeleteZoneAsync(_tenant, _staff, rest.Id, default);
        var gone = await _delivery.EstimateAsync(_tenant, "Can Tho", morning, default);
        Assert.True(gone.Configured);
        Assert.False(gone.Serviceable);

        await _delivery.UpdateZoneAsync(_tenant, _staff, hcm.Id, Zone("HCM", "Hồ Chí Minh", 0, 1, 1), default);
        var same = await _delivery.EstimateAsync(_tenant, "Ho Chi Minh", morning, default);
        Assert.Equal(new DateOnly(2026, 12, 1), same.Earliest);

        var missing = await Assert.ThrowsAsync<AppException>(() => _delivery.DeleteZoneAsync(_tenant, _staff, Guid.NewGuid(), default));
        Assert.Equal(404, missing.Status);
    }

    [IntegrationFact]
    public async Task A_complaint_is_taken_listed_for_staff_and_answered()
    {
        var made = await _complaints.CreateAsync(_tenant, _user,
            new NewComplaint(OrderNumber.ToLowerInvariant(), ComplaintKind.Defective, ComplaintResolution.Exchange, "Áo bị rách ở tay khi nhận hàng", null), default);
        Assert.StartsWith("KN", made.Number);
        Assert.Equal(OrderNumber, made.OrderNumber);
        Assert.Equal(ComplaintStatus.New, made.Status);

        var again = await Assert.ThrowsAsync<AppException>(() => _complaints.CreateAsync(_tenant, _user,
            new NewComplaint(OrderNumber, ComplaintKind.Defective, ComplaintResolution.Refund, "Vẫn là chiếc áo bị rách đó", null), default));
        Assert.Equal(409, again.Status);
        Assert.Contains(made.Number, again.Message);

        var otherKind = await _complaints.CreateAsync(_tenant, _user,
            new NewComplaint(OrderNumber, ComplaintKind.Late, ComplaintResolution.Apology, "Giao chậm hơn hẹn hai ngày", null), default);
        Assert.NotEqual(made.Number, otherKind.Number);

        var noOrder = await Assert.ThrowsAsync<AppException>(() => _complaints.CreateAsync(_tenant, _user,
            new NewComplaint("OD000000-NONE1", ComplaintKind.Other, ComplaintResolution.Other, "Một đơn không có thật", null), default));
        Assert.Equal(404, noOrder.Status);
        var tooShort = await Assert.ThrowsAsync<AppException>(() => _complaints.CreateAsync(_tenant, _user,
            new NewComplaint(null, ComplaintKind.Other, ComplaintResolution.Other, "xấu", null), default));
        Assert.Equal(400, tooShort.Status);

        var list = await _complaints.ListAsync(_tenant, ComplaintStatus.New, null, null, default);
        Assert.Equal(2, list.Total);
        Assert.All(list.Items, r => Assert.Equal("Nguyen Care", r.Customer));

        var needsNote = await Assert.ThrowsAsync<AppException>(() => _complaints.UpdateAsync(_tenant, _staff, made.Id,
            new UpdateComplaintRequest { Status = ComplaintStatus.Resolved }, default));
        Assert.Equal(400, needsNote.Status);
        var working = await _complaints.UpdateAsync(_tenant, _staff, made.Id, new UpdateComplaintRequest { Status = ComplaintStatus.InProgress }, default);
        Assert.Equal(ComplaintStatus.InProgress, working.Status);
        var done = await _complaints.UpdateAsync(_tenant, _staff, made.Id,
            new UpdateComplaintRequest { Status = ComplaintStatus.Resolved, Note = "Shop sẽ gửi áo mới trong 2 ngày." }, default);
        Assert.Equal(ComplaintStatus.Resolved, done.Status);
        var closed = await Assert.ThrowsAsync<AppException>(() => _complaints.UpdateAsync(_tenant, _staff, made.Id,
            new UpdateComplaintRequest { Status = ComplaintStatus.InProgress }, default));
        Assert.Equal(409, closed.Status);

        var detail = await _complaints.GetAsync(_tenant, made.Id, default);
        Assert.Equal("Nguyen Care", detail.Customer);
        Assert.Equal("Shop sẽ gửi áo mới trong 2 ngày.", detail.Complaint.StaffNote);
        Assert.NotNull(detail.OrderId);                     // the staff page links to the order
        var orderId = await _db.InTenantAsync(_tenant, ctx => ctx.Orders.Where(o => o.Number == OrderNumber).Select(o => o.Id).FirstAsync());
        Assert.Equal(orderId, detail.OrderId);

        var mine = await _complaints.ListMineAsync(_tenant, _user, default);
        Assert.Equal(2, mine.Count);
        Assert.Contains(mine, c => c.Number == made.Number && c.StaffNote != null);

        var stillOpen = await _complaints.ListAsync(_tenant, ComplaintStatus.New, null, null, default);
        Assert.Equal(1, stillOpen.Total);
    }

    [IntegrationFact]
    public async Task A_customer_can_send_only_a_few_complaints_a_day()
    {
        for (var i = 0; i < 5; i++)
            await _complaints.CreateAsync(_tenant, _user,
                new NewComplaint(null, ComplaintKind.Other, ComplaintResolution.Other, $"Góp ý số {i} về cách đóng gói hàng", null), default);
        var sixth = await Assert.ThrowsAsync<AppException>(() => _complaints.CreateAsync(_tenant, _user,
            new NewComplaint(null, ComplaintKind.Other, ComplaintResolution.Other, "Góp ý thứ sáu về cách đóng gói", null), default));
        Assert.Equal(429, sixth.Status);
    }
}
