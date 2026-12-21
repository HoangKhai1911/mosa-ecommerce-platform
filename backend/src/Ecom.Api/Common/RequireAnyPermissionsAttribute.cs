using Ecom.Api.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Ecom.Api.Common;

/// <summary>
/// Like <see cref="RequirePermissionsAttribute"/> but the caller needs only ONE of the listed tenant permissions
/// (for example "see the coupon list" is allowed with promotion.read or promotion.manage). Permissions are read from the
/// database on every request. Platform permissions are not accepted here: such an endpoint fails closed.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireAnyPermissionsAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly string[] _anyOf;

    public RequireAnyPermissionsAttribute(params string[] anyOf) => _anyOf = anyOf;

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

        if (_anyOf.Length == 0 || _anyOf.Any(p => p.StartsWith("platform.", StringComparison.Ordinal)))
        {
            context.Result = new StatusCodeResult(403); // misconfigured endpoint: fail closed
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
        if (!_anyOf.Any(granted.Contains)) context.Result = new StatusCodeResult(403);
    }
}
