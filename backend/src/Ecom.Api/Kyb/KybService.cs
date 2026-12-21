using System.ComponentModel.DataAnnotations;
using Ecom.Api.Common;
using Ecom.Api.Storage;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Kyb;

public sealed class UploadKybRequest
{
    [Required] public string DocType { get; init; } = "";
    [Required] public IFormFile? File { get; init; }
}

public sealed class ReviewKybRequest
{
    public bool Accept { get; init; }
    [MaxLength(500)] public string? Note { get; init; }
}

public sealed record KybDocDto(Guid Id, string DocType, string FileName, string ContentType, long SizeBytes, string Status, string? ReviewNote, DateTime CreatedAt);

/// <summary>KYB (know your business) documents: the owner uploads, a platform admin accepts or rejects each one.</summary>
public sealed class KybService
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int MaxDocuments = 10;
    private static readonly string[] DocTypes = { "BusinessLicense", "IdCard", "Other" };

    private readonly ITenantDb _db;
    private readonly IFileStore _files;
    public KybService(ITenantDb db, IFileStore files) { _db = db; _files = files; }

    private static KybDocDto ToDto(KybDocument d) => new(d.Id, d.DocType, d.FileName, d.ContentType, d.SizeBytes, d.Status.ToString(), d.ReviewNote, d.CreatedAt);

    /// <summary>Identify the file by its first bytes, never by the name or content type the client claims.</summary>
    private static (string Ext, string Mime)? Sniff(byte[] head)
    {
        if (head.Length >= 4 && head[0] == 0x25 && head[1] == 0x50 && head[2] == 0x44 && head[3] == 0x46) return (".pdf", "application/pdf");
        if (head.Length >= 4 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47) return (".png", "image/png");
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return (".jpg", "image/jpeg");
        return null;
    }

    public Task<List<KybDocDto>> ListAsync(Guid tenantId, CancellationToken ct) =>
        _db.InTenantAsync(tenantId, async ctx => (await ctx.KybDocuments.AsNoTracking().OrderBy(d => d.CreatedAt).ToListAsync(ct)).Select(ToDto).ToList(), ct);

    public async Task<KybDocDto> UploadAsync(Guid tenantId, Guid actor, string docType, IFormFile file, CancellationToken ct)
    {
        if (!DocTypes.Contains(docType)) throw new AppException(400, "Document type must be BusinessLicense, IdCard or Other");
        if (file.Length == 0) throw new AppException(400, "The file is empty");
        if (file.Length > MaxBytes) throw new AppException(400, "The file is larger than 5 MB");

        await using var stream = file.OpenReadStream();
        var head = new byte[8];
        var read = await stream.ReadAsync(head.AsMemory(0, 8), ct);
        var kind = Sniff(head[..read]) ?? throw new AppException(400, "Only PDF, PNG or JPEG files are accepted");
        stream.Position = 0;

        // Check state and limits first, then store the file, then record it; remove the file again if recording fails.
        var profileId = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var status = await ctx.Tenants.Where(t => t.Id == tenantId).Select(t => t.Status).FirstAsync(ct);
            if (status is TenantStatus.Closed or TenantStatus.Terminating)
                throw new AppException(409, "Documents cannot be changed for a closed store");
            if (await ctx.KybDocuments.CountAsync(ct) >= MaxDocuments) throw new AppException(409, $"At most {MaxDocuments} documents");
            return await ctx.CompanyProfiles.Where(p => p.TenantId == tenantId).Select(p => p.Id).FirstAsync(ct);
        }, ct);

        var key = await _files.SaveAsync($"kyb/{tenantId:N}", kind.Ext, stream, ct);
        try
        {
            var name = Path.GetFileName(file.FileName);
            if (name.Length > 200) name = name[^200..];
            return await _db.InTenantAsync(tenantId, ctx =>
            {
                var d = new KybDocument { TenantId = tenantId, ProfileId = profileId, DocType = docType, StorageKey = key, FileName = name, ContentType = kind.Mime, SizeBytes = file.Length };
                ctx.KybDocuments.Add(d);
                ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "kyb.uploaded", new { d.Id, docType }));
                return Task.FromResult(ToDto(d));
            }, ct);
        }
        catch
        {
            await _files.DeleteAsync(key, ct);
            throw;
        }
    }

    public async Task DeleteAsync(Guid tenantId, Guid actor, Guid id, CancellationToken ct)
    {
        var key = await _db.InTenantAsync(tenantId, async ctx =>
        {
            var status = await ctx.Tenants.Where(t => t.Id == tenantId).Select(t => t.Status).FirstAsync(ct);
            if (status is TenantStatus.Closed or TenantStatus.Terminating)
                throw new AppException(409, "Documents cannot be changed for a closed store");
            var d = await ctx.KybDocuments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new AppException(404, "Document not found");
            if (d.Status == KybDocStatus.Accepted) throw new AppException(409, "An accepted document cannot be removed");
            ctx.KybDocuments.Remove(d);
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, "kyb.deleted", new { id }));
            return d.StorageKey;
        }, ct);
        await _files.DeleteAsync(key, ct);
    }

    public async Task<(Stream Content, string ContentType, string FileName)> OpenAsync(Guid? tenantId, Guid id, CancellationToken ct)
    {
        Func<EcomDbContext, Task<KybDocument?>> find = ctx => ctx.KybDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (tenantId == null || x.TenantId == tenantId), ct);
        var d = (tenantId is { } t ? await _db.InTenantAsync(t, find, ct) : await _db.InSystemAsync(find, ct)) ?? throw new AppException(404, "Document not found");
        var s = await _files.OpenAsync(d.StorageKey, ct) ?? throw new AppException(404, "The stored file is missing");
        return (s, d.ContentType, d.FileName);
    }

    // ---------------- platform admin ----------------

    public Task<List<KybDocDto>> ListForAdminAsync(Guid tenantId, CancellationToken ct) =>
        _db.InSystemAsync(async ctx => (await ctx.KybDocuments.AsNoTracking().Where(d => d.TenantId == tenantId).OrderBy(d => d.CreatedAt).ToListAsync(ct)).Select(ToDto).ToList(), ct);

    public Task<KybDocDto> ReviewAsync(Guid actor, Guid tenantId, Guid id, ReviewKybRequest dto, CancellationToken ct) =>
        _db.InSystemAsync(async ctx =>
        {
            var d = await ctx.KybDocuments.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, ct) ?? throw new AppException(404, "Document not found");
            if (!dto.Accept && string.IsNullOrWhiteSpace(dto.Note)) throw new AppException(400, "Say why the document is rejected");
            d.Status = dto.Accept ? KybDocStatus.Accepted : KybDocStatus.Rejected;
            d.ReviewNote = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
            ctx.AuditLogs.Add(AuditLog.Create(tenantId, actor, dto.Accept ? "kyb.accepted" : "kyb.rejected", new { id }));
            return ToDto(d);
        }, ct);
}

[ApiController]
[Route("api")]
public sealed class KybController : ControllerBase
{
    private readonly KybService _svc;
    public KybController(KybService svc) => _svc = svc;

    private IActionResult Download((Stream Content, string ContentType, string FileName) f)
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(f.Content, f.ContentType, f.FileName);
    }

    [HttpGet("tenant/kyb"), RequirePermissions("company.read")]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _svc.ListAsync(User.RequireTenantId(), ct));

    [HttpPost("tenant/kyb"), RequirePermissions("company.write"), RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Upload([FromForm] UploadKybRequest dto, CancellationToken ct) =>
        Ok(await _svc.UploadAsync(User.RequireTenantId(), User.UserId(), dto.DocType, dto.File!, ct));

    [HttpDelete("tenant/kyb/{id:guid}"), RequirePermissions("company.write")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _svc.DeleteAsync(User.RequireTenantId(), User.UserId(), id, ct);
        return NoContent();
    }

    [HttpGet("tenant/kyb/{id:guid}/file"), RequirePermissions("company.read")]
    public async Task<IActionResult> File(Guid id, CancellationToken ct) => Download(await _svc.OpenAsync(User.RequireTenantId(), id, ct));

    [HttpGet("admin/tenants/{tenantId:guid}/kyb"), RequirePermissions(Permissions.PlatformTenantReview)]
    public async Task<IActionResult> AdminList(Guid tenantId, CancellationToken ct) => Ok(await _svc.ListForAdminAsync(tenantId, ct));

    [HttpGet("admin/tenants/{tenantId:guid}/kyb/{id:guid}/file"), RequirePermissions(Permissions.PlatformTenantReview)]
    public async Task<IActionResult> AdminFile(Guid tenantId, Guid id, CancellationToken ct)
    {
        var f = await _svc.OpenAsync(null, id, ct);
        return Download(f);
    }

    [HttpPost("admin/tenants/{tenantId:guid}/kyb/{id:guid}/review"), RequirePermissions(Permissions.PlatformTenantReview)]
    public async Task<IActionResult> Review(Guid tenantId, Guid id, ReviewKybRequest dto, CancellationToken ct) =>
        Ok(await _svc.ReviewAsync(User.UserId(), tenantId, id, dto, ct));
}
