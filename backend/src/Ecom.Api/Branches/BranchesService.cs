using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Branches;

public sealed class CreateBranchRequest
{
    [Required, MinLength(1), MaxLength(120)] public string Name { get; init; } = "";
    [MaxLength(300)] public string? Address { get; init; }
    [MaxLength(30)] public string? Phone { get; init; }
}

public sealed class UpdateBranchRequest
{
    [MinLength(1), MaxLength(120)] public string? Name { get; init; }
    [MaxLength(300)] public string? Address { get; init; }
    [MaxLength(30)] public string? Phone { get; init; }
    public bool? IsActive { get; init; }
}

public sealed record BranchDto(Guid Id, string Name, string? Address, string? Phone, bool IsActive, int Warehouses);

public sealed class BranchesService
{
    private readonly ITenantDb _db;
    public BranchesService(ITenantDb db) => _db = db;

    public Task<List<BranchDto>> ListAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx =>
        {
            var rows = await ctx.Branches.AsNoTracking().OrderBy(b => b.Name)
                .Select(b => new { b.Id, b.Name, b.Address, b.Phone, b.IsActive, Count = ctx.Warehouses.Count(w => w.BranchId == b.Id) }).ToListAsync(ct);
            return rows.Select(b => new BranchDto(b.Id, b.Name, b.Address, b.Phone, b.IsActive, b.Count)).ToList();
        }, ct);

    public async Task<BranchDto> CreateAsync(Guid tenantId, Guid actor, CreateBranchRequest dto, CancellationToken ct)
    {
        try
        {
            return await _db.InTenantAsync(tenantId, ctx =>
            {
                var b = new Branch { TenantId = tenantId, Name = dto.Name.Trim(), Address = Clean(dto.Address), Phone = CleanPhone(dto.Phone) };
                ctx.Branches.Add(b);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "branch.created", new { b.Id, b.Name }));
                return Task.FromResult(new BranchDto(b.Id, b.Name, b.Address, b.Phone, b.IsActive, 0));
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "A branch with this name already exists"); }
    }

    public async Task<BranchDto> UpdateAsync(Guid tenantId, Guid actor, Guid id, UpdateBranchRequest dto, CancellationToken ct)
    {
        try
        {
            return await _db.InTenantAsync(tenantId, async ctx =>
            {
                var b = await ctx.Branches.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Branch not found");
                if (dto.Name is { } n) b.Name = n.Trim();
                if (dto.Address is { } a) b.Address = Clean(a);
                if (dto.Phone is { } p) b.Phone = CleanPhone(p);
                if (dto.IsActive is { } active)
                {
                    if (!active && await ctx.Warehouses.AnyAsync(w => w.BranchId == id && w.IsActive, ct))
                        throw new AppException(409, "Deactivate or move this branch's warehouses first");
                    b.IsActive = active;
                }
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "branch.updated", new { b.Id, b.Name, b.IsActive }));
                var count = await ctx.Warehouses.CountAsync(w => w.BranchId == id, ct);
                return new BranchDto(b.Id, b.Name, b.Address, b.Phone, b.IsActive, count);
            }, ct);
        }
        catch (DbUpdateException e) when (SqlErrors.IsUniqueViolation(e)) { throw new AppException(409, "A branch with this name already exists"); }
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static readonly System.Text.RegularExpressions.Regex PhoneShape =
        new(@"^(\+84|0)\d{9,10}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Blank means "no phone". Otherwise spaces, dots, dashes and brackets are dropped and the rest must look like a
    /// Vietnamese number (0901234567, 02838221234, +84901234567), the same rule the checkout uses.
    /// </summary>
    public static string? CleanPhone(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var digits = System.Text.RegularExpressions.Regex.Replace(s.Trim(), @"[\s.\-()]", "");
        if (!PhoneShape.IsMatch(digits))
            throw new AppException(400, "Enter a phone number such as 0901234567 or +84901234567.");
        return digits;
    }
}

[ApiController]
[Route("api/branches")]
[RequirePermissions("branch.manage")]
public sealed class BranchesController : ControllerBase
{
    private readonly BranchesService _svc;
    public BranchesController(BranchesService svc) => _svc = svc;

    [HttpGet] public async Task<IActionResult> List(CancellationToken ct) => Ok(await _svc.ListAsync(User.RequireTenantId(), ct));

    [HttpPost] public async Task<IActionResult> Create(CreateBranchRequest dto, CancellationToken ct) =>
        Ok(await _svc.CreateAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPatch("{id:guid}")] public async Task<IActionResult> Update(Guid id, UpdateBranchRequest dto, CancellationToken ct) =>
        Ok(await _svc.UpdateAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));
}
