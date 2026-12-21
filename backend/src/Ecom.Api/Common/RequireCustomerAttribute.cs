using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Ecom.Domain;

namespace Ecom.Api.Common;

/// <summary>Only a Customer token issued for one specific store (utype=Customer and a tid claim).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireCustomerAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var u = context.HttpContext.User;
        if (u.Identity?.IsAuthenticated != true) { context.Result = new UnauthorizedResult(); return; }
        if (u.FindFirst("utype")?.Value != nameof(UserType.Customer) || u.TenantId() is null)
            context.Result = new StatusCodeResult(403);
    }
}
