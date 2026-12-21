using Ecom.Api.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Ecom.Api.Common;

/// <summary>
/// Declarative RBAC. Tenant permissions are read from the database on every request, so a revoked permission
/// takes effect immediately. Permissions starting with "platform." are checked against the PlatformAdmin user type.
/// Mixing platform and tenant permissions on one endpoint is rejected.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequirePermissionsAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly string[] _required;

    public RequirePermissionsAttribute(params string[] required) => _required = required;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        if (user.MustChangePassword())
        {
            context.Result = new ObjectResult(new ProblemDetails { Status = 403, Title = "Change your temporary password first" }) { StatusCode = 403 };
            return;
        }

        var platformCount = _required.Count(p => p.StartsWith("platform.", StringComparison.Ordinal));
        if (platformCount != 0 && platformCount != _required.Length)
        {
            context.Result = new StatusCodeResult(403); // misconfigured endpoint: fail closed
            return;
        }

        if (platformCount > 0)
        {
            // Current phase: a Platform Admin holds every platform.* permission; split into roles later.
            if (!user.IsPlatformAdmin()) context.Result = new StatusCodeResult(403);
            return;
        }

        var tenantId = user.TenantId();
        if (tenantId is null)
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        var perms = context.HttpContext.RequestServices.GetRequiredService<IPermissionService>();
        var granted = await perms.ForMemberAsync(user.UserId(), tenantId.Value);
        if (!_required.All(granted.Contains)) context.Result = new StatusCodeResult(403);
    }
}
