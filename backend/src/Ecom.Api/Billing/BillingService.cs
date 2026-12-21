using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Billing;

public sealed class PlanQuotas
{
    [Range(0, 10_000_000)] public int Products { get; init; }
    [Range(0, 100_000)] public int Staff { get; init; }
    [Range(0d, 2_000_000_000d)] public long AiTokensPerMonth { get; init; }
    [Range(0, 50)] public int LoyaltyTiers { get; init; }
}

public sealed class SavePlanRequest
{
    [Required, RegularExpression(@"^[a-z0-9_-]{2,50}$", ErrorMessage = "Code: 2-50 lowercase letters, digits, - _")] public string Code { get; init; } = "";
    [Required, MinLength(1), MaxLength(100)] public string Name { get; init; } = "";
    [Range(0, 100_000_000_000)] public long PriceVnd { get; init; }
    [Required] public PlanQuotas Quotas { get; init; } = new();
}

public sealed class ChangePlanRequest
{
    [Required, MaxLength(50)] public string PlanCode { get; init; } = "";
}

public sealed record PlanDto(Guid Id, string Code, string Name, long PriceVnd, PlanQuotas Quotas);
public sealed record SubscriptionDto(string PlanCode, string PlanName, string Status, DateTime PeriodEnd, int DaysLeft, bool Expired);
public sealed record UsageDto(int Products, int Staff);
public sealed record InvoiceDto(Guid Id, string PlanName, long AmountVnd, string Status, DateTime CreatedAt, DateTime DueAt, DateTime? PaidAt);
public sealed record BillingView(SubscriptionDto? Subscription, PlanQuotas? Quotas, UsageDto Usage, IReadOnlyList<InvoiceDto> Invoices);
public sealed record AdminInvoiceRow(Guid Id, Guid TenantId, string StoreName, string PlanName, long AmountVnd, string Status, DateTime CreatedAt, DateTime? PaidAt);

/// <summary>
/// Plans, subscriptions and invoices. Payment is manual: the store picks a plan, an open invoice is created, and a platform
/// admin marks it paid after the bank transfer arrives; that switches the plan and extends the period by 30 days.
/// </summary>
public sealed class BillingService
{
    public const int PeriodDays = 30;
    public const int TrialDays = 30;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ITenantDb _db;
    public BillingService(ITenantDb db) => _db = db;

    public static PlanQuotas ParseQuotas(string json)
    {
        try { return JsonSerializer.Deserialize<PlanQuotas>(json, Json) ?? new PlanQuotas(); }
        catch (JsonException) { return new PlanQuotas(); }
    }

    private static PlanDto ToDto(Plan p) => new(p.Id, p.Code, p.Name, p.PriceVnd, ParseQuotas(p.Quotas));

    /// <summary>Called inside the registration transaction: every new store starts on the trial plan.</summary>
    public static async Task StartTrialAsync(EcomDbContext ctx, Tenant tenant, CancellationToken ct)
    {
        var trial = await ctx.Plans.FirstOrDefaultAsync(p => p.Code == "trial", ct);
        if (trial is null) return;
        tenant.PlanId = trial.Id;
        ctx.Subscriptions.Add(new Subscription { TenantId = tenant.Id, PlanId = trial.Id, Status = SubscriptionStatus.Trialing, PeriodEnd = DateTime.UtcNow.AddDays(TrialDays) });
    }

    // ---------------- store owner ----------------

    public Task<List<PlanDto>> ListPlansAsync(CancellationToken ct) =>
        _db.UnscopedAsync(async ctx => (await ctx.Plans.AsNoTracking().OrderBy(p => p.PriceVnd).ToListAsync(ct)).Select(ToDto).ToList(), ct);

    public Task<BillingView> GetAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, ctx => LoadAsync(ctx, tenantId, ct), ct);

    private static async Task<BillingView> LoadAsync(EcomDbContext ctx, Guid tenantId, CancellationToken ct)
    {
        var sub = await ctx.Subscriptions.AsNoTracking().Where(s => s.TenantId == tenantId).OrderByDescending(s => s.PeriodEnd).FirstOrDefaultAsync(ct);
        Plan? plan = null;
        var planId = sub?.PlanId ?? await ctx.Tenants.Where(t => t.Id == tenantId).Select(t => t.PlanId).FirstOrDefaultAsync(ct);
        if (planId is { } pid) plan = await ctx.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid, ct);

        var usage = new UsageDto(
            await ctx.Products.CountAsync(p => p.Status != ProductStatus.Archived, ct),
            await ctx.Memberships.CountAsync(m => m.TenantId == tenantId && m.Status != MembershipStatus.Disabled, ct));

        var invoiceRows = await (from i in ctx.Invoices.AsNoTracking()
                                 join p in ctx.Plans on i.PlanId equals p.Id into pj
                                 from p in pj.DefaultIfEmpty()
                                 orderby i.CreatedAt descending
                                 select new { i.Id, PlanName = p == null ? "-" : p.Name, i.AmountVnd, i.Status, i.CreatedAt, i.DueAt, i.PaidAt }).Take(20).ToListAsync(ct);

        SubscriptionDto? subDto = null;
        if (sub is not null && plan is not null)
        {
            var left = (int)Math.Ceiling((sub.PeriodEnd - DateTime.UtcNow).TotalDays);
            subDto = new SubscriptionDto(plan.Code, plan.Name, sub.Status.ToString(), sub.PeriodEnd, Math.Max(left, 0), sub.PeriodEnd < DateTime.UtcNow);
        }
        return new BillingView(subDto, plan is null ? null : ParseQuotas(plan.Quotas), usage,
            invoiceRows.Select(i => new InvoiceDto(i.Id, i.PlanName, i.AmountVnd, i.Status.ToString(), i.CreatedAt, i.DueAt, i.PaidAt)).ToList());
    }

    /// <summary>
    /// Free plan: switches immediately. Paid plan (or renewing the current paid plan): creates an open invoice; the plan switches
    /// when a platform admin marks it paid. Refuses a plan whose limits are below what the store already uses.
    /// </summary>
    public Task<BillingView> ChangePlanAsync(Guid tenantId, Guid actor, string planCode, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var plan = await ctx.Plans.FirstOrDefaultAsync(p => p.Code == planCode, ct) ?? throw new AppException(404, "Plan not found");
            var tenant = await ctx.Tenants.FirstAsync(t => t.Id == tenantId, ct);
            var sub = await ctx.Subscriptions.Where(s => s.TenantId == tenantId).OrderByDescending(s => s.PeriodEnd).FirstOrDefaultAsync(ct);
            var current = tenant.PlanId == plan.Id;

            if (plan.PriceVnd == 0 && current) throw new AppException(400, "You are already on this plan");
            if (await ctx.Invoices.AnyAsync(i => i.Status == InvoiceStatus.Open, ct))
                throw new AppException(409, "You already have an unpaid invoice. Pay it or ask the platform to cancel it first");

            var q = ParseQuotas(plan.Quotas);
            var products = await ctx.Products.CountAsync(p => p.Status != ProductStatus.Archived, ct);
            var staff = await ctx.Memberships.CountAsync(m => m.TenantId == tenantId && m.Status != MembershipStatus.Disabled, ct);
            if (products > q.Products) throw new AppException(409, $"This plan allows {q.Products} products; you have {products}. Archive some first");
            if (staff > q.Staff) throw new AppException(409, $"This plan allows {q.Staff} staff accounts; you have {staff}. Remove some first");

            if (sub is null)
            {
                sub = new Subscription { TenantId = tenantId, PlanId = plan.Id, Status = SubscriptionStatus.Active, PeriodEnd = DateTime.UtcNow.AddDays(PeriodDays) };
                ctx.Subscriptions.Add(sub);
            }

            if (plan.PriceVnd == 0)
            {
                tenant.PlanId = plan.Id; sub.PlanId = plan.Id; sub.Status = SubscriptionStatus.Active;
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "billing.plan_changed", new { plan = plan.Code }));
            }
            else
            {
                ctx.Invoices.Add(new Invoice { TenantId = tenantId, SubscriptionId = sub.Id, PlanId = plan.Id, AmountVnd = plan.PriceVnd, DueAt = DateTime.UtcNow.AddDays(7) });
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "billing.invoice_created", new { plan = plan.Code, amount = plan.PriceVnd }));
            }
            await ctx.SaveChangesAsync(ct);
            return await LoadAsync(ctx, tenantId, ct);
        }, ct);

    // ---------------- platform admin ----------------

    public Task<PlanDto> CreatePlanAsync(Guid actor, SavePlanRequest dto, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            if (await ctx.Plans.AnyAsync(p => p.Code == dto.Code, ct)) throw new AppException(409, "A plan with this code already exists");
            var plan = new Plan { Code = dto.Code, Name = dto.Name.Trim(), PriceVnd = dto.PriceVnd, Quotas = JsonSerializer.Serialize(dto.Quotas, Json) };
            ctx.Plans.Add(plan);
            ctx.AuditLogs.Add(AuditLog.Create(null, actor, "plan.created", new { plan.Code, plan.PriceVnd }));
            return ToDto(plan);
        }, ct);

    /// <summary>The code is permanent; name, price and quotas can change (they apply to the next invoice and to limits at once).</summary>
    public Task<PlanDto> UpdatePlanAsync(Guid actor, Guid id, SavePlanRequest dto, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var plan = await ctx.Plans.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new AppException(404, "Plan not found");
            if (!string.Equals(plan.Code, dto.Code, StringComparison.Ordinal)) throw new AppException(400, "The plan code cannot be changed");
            plan.Name = dto.Name.Trim(); plan.PriceVnd = dto.PriceVnd; plan.Quotas = JsonSerializer.Serialize(dto.Quotas, Json);
            ctx.AuditLogs.Add(AuditLog.Create(null, actor, "plan.updated", new { plan.Code, plan.PriceVnd }));
            return ToDto(plan);
        }, ct);

    public Task<List<AdminInvoiceRow>> ListInvoicesAsync(InvoiceStatus? status, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var q = ctx.Invoices.AsNoTracking().AsQueryable();
            if (status is { } s) q = q.Where(i => i.Status == s);
            var rows = await (from i in q
                              join t in ctx.Tenants on i.TenantId equals t.Id
                              join p in ctx.Plans on i.PlanId equals p.Id into pj
                              from p in pj.DefaultIfEmpty()
                              orderby i.CreatedAt descending
                              select new { i.Id, i.TenantId, Store = t.Name, PlanName = p == null ? "-" : p.Name, i.AmountVnd, i.Status, i.CreatedAt, i.PaidAt }).Take(200).ToListAsync(ct);
            return rows.Select(r => new AdminInvoiceRow(r.Id, r.TenantId, r.Store, r.PlanName, r.AmountVnd, r.Status.ToString(), r.CreatedAt, r.PaidAt)).ToList();
        }, ct);

    /// <summary>The bank transfer arrived: close the invoice, switch the store to the invoiced plan, extend the period by 30 days.</summary>
    public Task<bool> MarkPaidAsync(Guid actor, Guid invoiceId, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var inv = await ctx.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct) ?? throw new AppException(404, "Invoice not found");
            if (inv.Status != InvoiceStatus.Open) throw new AppException(409, "Only an open invoice can be marked paid");
            var sub = await ctx.Subscriptions.FirstAsync(s => s.Id == inv.SubscriptionId, ct);
            var tenant = await ctx.Tenants.FirstAsync(t => t.Id == inv.TenantId, ct);
            var planId = inv.PlanId ?? sub.PlanId;

            inv.Status = InvoiceStatus.Paid; inv.PaidAt = DateTime.UtcNow;
            sub.PlanId = planId; tenant.PlanId = planId; sub.Status = SubscriptionStatus.Active;
            sub.PeriodEnd = (sub.PeriodEnd > DateTime.UtcNow ? sub.PeriodEnd : DateTime.UtcNow).AddDays(PeriodDays);
            ctx.AuditLogs.Add(AuditLog.Create(inv.TenantId, actor, "billing.invoice_paid", new { invoiceId, amount = inv.AmountVnd }));
            return true;
        }, ct);

    public Task<bool> VoidInvoiceAsync(Guid actor, Guid invoiceId, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var inv = await ctx.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct) ?? throw new AppException(404, "Invoice not found");
            if (inv.Status != InvoiceStatus.Open) throw new AppException(409, "Only an open invoice can be cancelled");
            inv.Status = InvoiceStatus.Void;
            ctx.AuditLogs.Add(AuditLog.Create(inv.TenantId, actor, "billing.invoice_voided", new { invoiceId }));
            return true;
        }, ct);
}

[ApiController]
[Route("api")]
public sealed class BillingController : ControllerBase
{
    private readonly BillingService _svc;
    public BillingController(BillingService svc) => _svc = svc;

    [HttpGet("billing/plans"), RequirePermissions("company.read")]
    public async Task<IActionResult> Plans(CancellationToken ct) => Ok(await _svc.ListPlansAsync(ct));

    [HttpGet("billing"), RequirePermissions("company.read")]
    public async Task<IActionResult> Mine(CancellationToken ct) => Ok(await _svc.GetAsync(User.RequireTenantId(), ct));

    [HttpPost("billing/change-plan"), RequirePermissions("company.write")]
    public async Task<IActionResult> Change(ChangePlanRequest dto, CancellationToken ct) =>
        Ok(await _svc.ChangePlanAsync(User.RequireTenantId(), User.UserId(), dto.PlanCode, ct));

    [HttpGet("admin/plans"), RequirePermissions("platform.plan.manage")]
    public async Task<IActionResult> AdminPlans(CancellationToken ct) => Ok(await _svc.ListPlansAsync(ct));

    [HttpPost("admin/plans"), RequirePermissions("platform.plan.manage")]
    public async Task<IActionResult> CreatePlan(SavePlanRequest dto, CancellationToken ct) => Ok(await _svc.CreatePlanAsync(User.UserId(), dto, ct));

    [HttpPut("admin/plans/{id:guid}"), RequirePermissions("platform.plan.manage")]
    public async Task<IActionResult> UpdatePlan(Guid id, SavePlanRequest dto, CancellationToken ct) => Ok(await _svc.UpdatePlanAsync(User.UserId(), id, dto, ct));

    [HttpGet("admin/invoices"), RequirePermissions("platform.plan.manage")]
    public async Task<IActionResult> Invoices([FromQuery] InvoiceStatus? status, CancellationToken ct) => Ok(await _svc.ListInvoicesAsync(status, ct));

    [HttpPost("admin/invoices/{id:guid}/mark-paid"), RequirePermissions("platform.plan.manage")]
    public async Task<IActionResult> MarkPaid(Guid id, CancellationToken ct) => Ok(new { ok = await _svc.MarkPaidAsync(User.UserId(), id, ct) });

    [HttpPost("admin/invoices/{id:guid}/void"), RequirePermissions("platform.plan.manage")]
    public async Task<IActionResult> Void(Guid id, CancellationToken ct) => Ok(new { ok = await _svc.VoidInvoiceAsync(User.UserId(), id, ct) });
}
