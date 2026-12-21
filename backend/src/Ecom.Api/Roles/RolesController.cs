using Ecom.Api.Common;
using Ecom.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Ecom.Api.Roles;

// The tenant id always comes from the verified token (User.RequireTenantId), never from the URL or body.
[ApiController]
[Route("api/roles")]
[RequirePermissions(Permissions.RoleManage)]
public sealed class RolesController : ControllerBase
{
    private readonly RolesService _roles;

    public RolesController(RolesService roles) => _roles = roles;

    [HttpGet("permissions")]
    public IActionResult Catalog() => Ok(_roles.Catalog());

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _roles.ListAsync(User.RequireTenantId(), ct));

    [HttpPost]
    public async Task<IActionResult> Create(CreateRoleRequest dto, CancellationToken ct) =>
        Ok(await _roles.CreateAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateRoleRequest dto, CancellationToken ct) =>
        Ok(await _roles.UpdateAsync(User.RequireTenantId(), User.UserId(), id, dto, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct) =>
        Ok(await _roles.RemoveAsync(User.RequireTenantId(), User.UserId(), id, ct));
}
