using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Reports;

public sealed record DailyPoint(string Date, int Orders, long RevenueVnd);
public sealed record StatusCount(string Status, int Count);
public sealed record TopProduct(string Name, int Quantity, long RevenueVnd);
public sealed record MethodSplit(string Method, int Orders, long RevenueVnd);
public sealed record SalesReport(
    string From, string To, int Orders, long RevenueVnd, long AverageOrderVnd, int NewCustomers,
    IReadOnlyList<DailyPoint> Daily, IReadOnlyList<StatusCount> ByStatus,
    IReadOnlyList<TopProduct> TopProducts, IReadOnlyList<MethodSplit> ByMethod);

public sealed record TierSlice(string Tier, int Customers);
public sealed record TopCustomer(Guid AccountId, string FullName, string? TierName, long LifetimeSpendVnd, long PointsBalance);
public sealed record CustomerReport(int TotalCustomers, long PointsOutstanding, IReadOnlyList<TierSlice> Tiers, IReadOnlyList<TopCustomer> Top);

public sealed record AuditRow(Guid Id, string Action, string? Actor, string Detail, DateTime CreatedAt, Guid? ActorId = null);

/// <summary>Read-only reporting for one store. Everything runs inside the tenant scope, so row-level security applies.</summary>
public sealed class ReportsService
{
    // Dates in the API are calendar days in Vietnam (UTC+7); the database stores UTC.
    private const int VietnamOffsetHours = 7;
    private const int MaxRangeDays = 366;

    /// <summary>Orders that count as a sale: money is (or will be, for COD) collected and the order was not cancelled or refunded.</summary>
    private static readonly OrderStatus[] SaleStatuses = { OrderStatus.Paid, OrderStatus.Packed, OrderStatus.Shipped, OrderStatus.Delivered };

    private readonly ITenantDb _db;
    public ReportsService(ITenantDb db) => _db = db;

    public Task<SalesReport> SalesAsync(Guid tenantId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var today = DateTime.UtcNow.AddHours(VietnamOffsetHours).Date;
        var fromDay = (from ?? today.AddDays(-29)).Date;
        var toDay = (to ?? today).Date;
        if (toDay < fromDay) throw new AppException(400, "The end date must not be before the start date");
        if ((toDay - fromDay).TotalDays + 1 > MaxRangeDays) throw new AppException(400, $"The range is limited to {MaxRangeDays} days");

        var startUtc = fromDay.AddHours(-VietnamOffsetHours);
        var endUtc = toDay.AddDays(1).AddHours(-VietnamOffsetHours);

        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var inRange = ctx.Orders.AsNoTracking().Where(o => o.CreatedAt >= startUtc && o.CreatedAt < endUtc);
            var sales = inRange.Where(o => SaleStatuses.Contains(o.Status));

            var totals = await sales.GroupBy(o => 1)
                .Select(g => new { Count = g.Count(), Sum = g.Sum(o => o.TotalVnd) }).FirstOrDefaultAsync(ct);
            var orderCount = totals?.Count ?? 0;
            var revenue = totals?.Sum ?? 0;

            var dailyRows = await sales
                .GroupBy(o => o.CreatedAt.AddHours(VietnamOffsetHours).Date)
                .Select(g => new { Day = g.Key, Count = g.Count(), Sum = g.Sum(o => o.TotalVnd) })
                .ToListAsync(ct);
            var byDay = dailyRows.ToDictionary(r => r.Day.Date, r => r);
            var daily = new List<DailyPoint>();
            for (var d = fromDay; d <= toDay; d = d.AddDays(1)) // zero-filled so charts have a continuous axis
                daily.Add(byDay.TryGetValue(d, out var hit) ? new DailyPoint(d.ToString("yyyy-MM-dd"), hit.Count, hit.Sum) : new DailyPoint(d.ToString("yyyy-MM-dd"), 0, 0));

            var statusRows = await inRange.GroupBy(o => o.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
            var byStatus = statusRows.OrderBy(r => r.Key).Select(r => new StatusCount(r.Key.ToString(), r.Count)).ToList();

            var methodRows = await sales.GroupBy(o => o.PaymentMethod)
                .Select(g => new { g.Key, Count = g.Count(), Sum = g.Sum(o => o.TotalVnd) }).ToListAsync(ct);
            var byMethod = methodRows.Select(r => new MethodSplit(r.Key.ToString(), r.Count, r.Sum)).ToList();

            var saleStatuses = SaleStatuses;
            var topRows = await ctx.OrderItems.AsNoTracking()
                .Where(i => ctx.Orders.Any(o => o.Id == i.OrderId && saleStatuses.Contains(o.Status) && o.CreatedAt >= startUtc && o.CreatedAt < endUtc))
                .GroupBy(i => i.ProductName)
                .Select(g => new { Name = g.Key, Qty = g.Sum(i => i.Quantity), Revenue = g.Sum(i => i.LineTotalVnd) })
                .OrderByDescending(x => x.Revenue).Take(10).ToListAsync(ct);

            var newCustomers = await ctx.CustomerAccounts.AsNoTracking().CountAsync(a => a.CreatedAt >= startUtc && a.CreatedAt < endUtc, ct);

            return new SalesReport(
                fromDay.ToString("yyyy-MM-dd"), toDay.ToString("yyyy-MM-dd"), orderCount, revenue,
                orderCount == 0 ? 0 : revenue / orderCount, newCustomers, daily, byStatus,
                topRows.Select(t => new TopProduct(t.Name, t.Qty, t.Revenue)).ToList(), byMethod);
        }, ct);
    }

    public Task<CustomerReport> CustomersAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var tiers = await ctx.VipTiers.AsNoTracking().OrderBy(t => t.MinSpendVnd).ToListAsync(ct);
            var counts = await ctx.CustomerAccounts.AsNoTracking().GroupBy(a => a.TierId)
                .Select(g => new { TierId = g.Key, Count = g.Count() }).ToListAsync(ct);
            var slices = new List<TierSlice>();
            var noTier = counts.Where(c => c.TierId == null).Sum(c => c.Count);
            if (noTier > 0 || tiers.Count == 0) slices.Add(new TierSlice("No tier", noTier));
            foreach (var t in tiers) slices.Add(new TierSlice(t.Name, counts.Where(c => c.TierId == t.Id).Sum(c => c.Count)));

            var total = await ctx.CustomerAccounts.AsNoTracking().CountAsync(ct);
            var points = await ctx.CustomerAccounts.AsNoTracking().SumAsync(a => (long?)a.PointsBalance, ct) ?? 0;

            var top = await ctx.CustomerAccounts.AsNoTracking()
                .OrderByDescending(a => a.LifetimeSpendVnd).ThenBy(a => a.FullName).Take(10)
                .Select(a => new { a.Id, a.FullName, a.TierId, a.LifetimeSpendVnd, a.PointsBalance }).ToListAsync(ct);
            var tierNames = tiers.ToDictionary(t => t.Id, t => t.Name);
            return new CustomerReport(total, points, slices,
                top.Select(a => new TopCustomer(a.Id, a.FullName, a.TierId is { } id && tierNames.TryGetValue(id, out var n) ? n : null, a.LifetimeSpendVnd, a.PointsBalance)).ToList());
        }, ct);

    public Task<PageResult<AuditRow>> AuditAsync(Guid tenantId, string? action, Guid? actorId, DateTime? from, DateTime? to, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize, 100);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var q = ctx.AuditLogs.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(action)) { var prefix = action.Trim(); q = q.Where(a => a.Action.StartsWith(prefix)); }
            if (actorId is { } who) q = q.Where(a => a.ActorId == who);
            if (from is { } f) { var startUtc = f.Date.AddHours(-VietnamOffsetHours); q = q.Where(a => a.CreatedAt >= startUtc); }
            if (to is { } t) { var endUtc = t.Date.AddDays(1).AddHours(-VietnamOffsetHours); q = q.Where(a => a.CreatedAt < endUtc); }

            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(a => a.CreatedAt).Skip((p - 1) * size).Take(size)
                .Select(a => new
                {
                    a.Id, a.Action, a.Detail, a.CreatedAt, a.ActorId,
                    Actor = ctx.Users.Where(u => u.Id == a.ActorId).Select(u => u.Email).FirstOrDefault(),
                }).ToListAsync(ct);
            return new PageResult<AuditRow>(rows.Select(r => new AuditRow(r.Id, r.Action, r.Actor, r.Detail, r.CreatedAt, r.ActorId)).ToList(), p, size, total);
        }, ct);
    }
}

[ApiController]
[Route("api")]
public sealed class ReportsController : ControllerBase
{
    private readonly ReportsService _svc;
    public ReportsController(ReportsService svc) => _svc = svc;

    [HttpGet("reports/sales"), RequirePermissions("report.read")]
    public async Task<IActionResult> Sales([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct) =>
        Ok(await _svc.SalesAsync(User.RequireTenantId(), from, to, ct));

    [HttpGet("reports/customers"), RequirePermissions("customer.segment.read")]
    public async Task<IActionResult> Customers(CancellationToken ct) => Ok(await _svc.CustomersAsync(User.RequireTenantId(), ct));

    [HttpGet("audit"), RequirePermissions("audit.read")]
    public async Task<IActionResult> Audit([FromQuery] string? action, [FromQuery] Guid? actorId, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.AuditAsync(User.RequireTenantId(), action, actorId, from, to, page, pageSize, ct));
}
