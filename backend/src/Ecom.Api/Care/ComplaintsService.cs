using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ecom.Api.Common;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Care;

public sealed record NewComplaint(string? OrderNumber, ComplaintKind Kind, ComplaintResolution Desired, string Description, Guid? ConversationId);

public sealed record ComplaintDto(Guid Id, string Number, string? OrderNumber, ComplaintKind Kind, ComplaintResolution Desired, string Description,
    ComplaintStatus Status, string? StaffNote, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record ComplaintRow(Guid Id, string Number, string? OrderNumber, ComplaintKind Kind, ComplaintStatus Status, string Customer, string? Phone, DateTime CreatedAt);

public sealed record ComplaintDetail(ComplaintDto Complaint, string Customer, string? Phone, Guid? ConversationId, Guid? OrderId);

public sealed class UpdateComplaintRequest
{
    public ComplaintStatus Status { get; init; }
    [MaxLength(1000)] public string? Note { get; init; }
}

public sealed class ComplaintsService
{
    private const int DailyLimitPerCustomer = 5;
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly ITenantDb _db;
    public ComplaintsService(ITenantDb db) => _db = db;

    // ---------------- customer side (called by the assistant for a signed-in shopper) ----------------

    public async Task<ComplaintDto> CreateAsync(Guid tenantId, Guid userId, NewComplaint input, CancellationToken ct)
    {
        var description = input.Description.Trim();
        if (description.Length < 10) throw new AppException(400, "Please describe the problem in a few words (at least 10 characters)");
        if (description.Length > 1500) description = description[..1500];

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await _db.InTenantAsync(tenantId, async ctx =>
                {
                    var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
                    var now = DateTime.UtcNow;
                    var since = now.AddHours(-24);
                    if (await ctx.Complaints.CountAsync(x => x.CustomerAccountId == account && x.CreatedAt >= since, ct) >= DailyLimitPerCustomer)
                        throw new AppException(429, "Too many complaints today. A team member will follow up on the ones already sent.");

                    Guid? orderId = null;
                    string? orderNumber = null;
                    if (!string.IsNullOrWhiteSpace(input.OrderNumber))
                    {
                        var number = input.OrderNumber.Trim().ToUpperInvariant();
                        var order = await ctx.Orders.AsNoTracking().Where(o => o.CustomerAccountId == account && o.Number == number)
                            .Select(o => new { o.Id, o.Number }).FirstOrDefaultAsync(ct) ?? throw new AppException(404, "Order not found");
                        orderId = order.Id;
                        orderNumber = order.Number;
                        var kind = input.Kind;
                        var open = await ctx.Complaints.AsNoTracking()
                            .Where(x => x.OrderId == orderId && x.Kind == kind && (x.Status == ComplaintStatus.New || x.Status == ComplaintStatus.InProgress))
                            .Select(x => x.Number).FirstOrDefaultAsync(ct);
                        if (open is not null) throw new AppException(409, $"There is already an open complaint of this kind about this order: {open}");
                    }

                    var complaint = new Complaint
                    {
                        TenantId = tenantId, Number = NewNumber(now), CustomerAccountId = account, OrderId = orderId, OrderNumber = orderNumber,
                        ConversationId = input.ConversationId, Kind = input.Kind, Desired = input.Desired, Description = description,
                        Status = ComplaintStatus.New, CreatedAt = now, UpdatedAt = now,
                    };
                    ctx.Complaints.Add(complaint);
                    ctx.AuditLogs.Add(AuditLog.Create(tenantId, userId, "complaint.created", new { complaint.Id, complaint.Number, complaint.OrderNumber, complaint.Kind }));
                    return ToDto(complaint);
                }, ct);
            }
            catch (DbUpdateException e) when (attempt < 2 && SqlErrors.IsUniqueViolation(e)) { }   // number collision: draw another
        }
    }

    public Task<List<ComplaintDto>> ListMineAsync(Guid tenantId, Guid userId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var account = await CustomersService.RequireAccountIdAsync(ctx, tenantId, userId, ct);
            var rows = await ctx.Complaints.AsNoTracking().Where(x => x.CustomerAccountId == account)
                .OrderByDescending(x => x.CreatedAt).Take(10).ToListAsync(ct);
            return rows.Select(ToDto).ToList();
        }, ct);

    // ---------------- staff side ----------------

    public Task<PageResult<ComplaintRow>> ListAsync(Guid tenantId, ComplaintStatus? status, int? page, int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return _db.InTenantAsync(tenantId, async ctx =>
        {
            var query = ctx.Complaints.AsNoTracking().AsQueryable();
            if (status is { } st) query = query.Where(x => x.Status == st);
            var total = await query.CountAsync(ct);
            var items = await (from x in query
                               join a in ctx.CustomerAccounts.AsNoTracking() on x.CustomerAccountId equals a.Id
                               orderby (x.Status == ComplaintStatus.New || x.Status == ComplaintStatus.InProgress) ? 0 : 1, x.CreatedAt descending
                               select new ComplaintRow(x.Id, x.Number, x.OrderNumber, x.Kind, x.Status, a.FullName, a.Phone, x.CreatedAt))
                .Skip((p - 1) * size).Take(size).ToListAsync(ct);
            return new PageResult<ComplaintRow>(items, p, size, total);
        }, ct);
    }

    public Task<ComplaintDetail> GetAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var x = await ctx.Complaints.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new AppException(404, "Complaint not found");
            var who = await ctx.CustomerAccounts.AsNoTracking().Where(a => a.Id == x.CustomerAccountId)
                .Select(a => new { a.FullName, a.Phone }).FirstOrDefaultAsync(ct);
            return new ComplaintDetail(ToDto(x), who?.FullName ?? "", who?.Phone, x.ConversationId, x.OrderId);
        }, ct);

    /// <summary>New moves to InProgress, Resolved or Rejected; a closed complaint stays closed. Closing needs a note, because that is the answer the customer reads.</summary>
    public Task<ComplaintDto> UpdateAsync(Guid tenantId, Guid actor, Guid id, UpdateComplaintRequest dto, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var c = await ctx.Complaints.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Complaint not found");
            if (c.Status == ComplaintStatus.Resolved || c.Status == ComplaintStatus.Rejected) throw new AppException(409, "This complaint is already closed");
            if (dto.Status == ComplaintStatus.New) throw new AppException(400, "A complaint cannot go back to New");
            var closing = dto.Status == ComplaintStatus.Resolved || dto.Status == ComplaintStatus.Rejected;
            var note = dto.Note?.Trim();
            if (closing && (note is null || note.Length < 3)) throw new AppException(400, "Write a short answer for the customer");

            var now = DateTime.UtcNow;
            c.Status = dto.Status;
            if (!string.IsNullOrEmpty(note)) c.StaffNote = note;
            c.HandledBy = actor;
            c.UpdatedAt = now;
            if (closing) c.ResolvedAt = now;
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "complaint.updated", new { c.Id, c.Number, dto.Status }));
            return ToDto(c);
        }, ct);

    // ---------------- helpers ----------------

    /// <summary>KN + date + 5 characters without 0/O/1/I, for example KN250101-AB3CD. Easy to read over the phone.</summary>
    public static string NewNumber(DateTime nowUtc)
    {
        Span<byte> bytes = stackalloc byte[5];
        RandomNumberGenerator.Fill(bytes);
        var sb = new StringBuilder("KN").Append(nowUtc.ToString("yyMMdd", CultureInfo.InvariantCulture)).Append('-');
        foreach (var b in bytes) sb.Append(Alphabet[b % Alphabet.Length]);
        return sb.ToString();
    }

    private static ComplaintDto ToDto(Complaint c) =>
        new(c.Id, c.Number, c.OrderNumber, c.Kind, c.Desired, c.Description, c.Status, c.StaffNote, c.CreatedAt, c.UpdatedAt);
}

/// <summary>Staff side. Uses the customer-chat permission: whoever answers customers also handles their complaints.</summary>
[ApiController]
[Route("api/complaints")]
public sealed class ComplaintsController : ControllerBase
{
    private readonly ComplaintsService _svc;
    public ComplaintsController(ComplaintsService svc) => _svc = svc;

    [HttpGet, RequirePermissions("chat.reply")]
    public async Task<IActionResult> List([FromQuery] ComplaintStatus? status, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _svc.ListAsync(User.RequireTenantId(), status, page, pageSize, ct));

    [HttpGet("{id:guid}"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await _svc.GetAsync(User.RequireTenantId(), id, ct));

    [HttpPost("{id:guid}/update"), RequirePermissions("chat.reply")]
    public async Task<IActionResult> Update(Guid id, UpdateComplaintRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));
}
