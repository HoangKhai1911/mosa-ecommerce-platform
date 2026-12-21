using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Common;

/// <summary>
/// For endpoints that only make sense for an operational store (storefront, checkout, AI chat, ...).
/// Rejects tenants that are not Active (draft, under review, suspended, ...).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireActiveTenantAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var tenantId = context.HttpContext.User.TenantId();
        if (tenantId is null)
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<ITenantDb>();
        var status = await db.InTenantAsync(tenantId.Value, async ctx =>
            await ctx.Tenants.Where(t => t.Id == tenantId.Value).Select(t => (TenantStatus?)t.Status).FirstOrDefaultAsync());

        if (status is null || !TenantStateMachine.IsOperational(status.Value))
            context.Result = new ObjectResult(new ProblemDetails { Status = 403, Title = "This store is not active" }) { StatusCode = 403 };
    }
}
