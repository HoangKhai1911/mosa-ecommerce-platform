using Ecom.Api.Common;
using Ecom.Domain;
using Ecom.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ecom.Api.Orders;

/// <summary>Tells the customer when staff ship, deliver or cancel their order. A mail problem never undoes the status change.</summary>
public sealed class OrderNotifier
{
    private readonly ITenantDb _db;
    private readonly IMailer _mailer;
    private readonly ILogger<OrderNotifier> _log;
    public OrderNotifier(ITenantDb db, IMailer mailer, ILogger<OrderNotifier> log) { _db = db; _mailer = mailer; _log = log; }

    public async Task NotifyAsync(Guid tenantId, Guid orderId, string number, OrderStatus status)
    {
        var (subject, line) = status switch
        {
            OrderStatus.Packed => ($"Order {number} is being prepared", "Your order has been packed and will be handed to the carrier soon."),
            OrderStatus.Shipped => ($"Order {number} is on its way", "Your order has been shipped."),
            OrderStatus.Delivered => ($"Order {number} was delivered", "Your order has been delivered. Thank you for shopping with us."),
            OrderStatus.Cancelled => ($"Order {number} was cancelled", "Your order has been cancelled by the store. Any reserved items were released."),
            _ => (null, null),
        };
        if (subject is null) return;
        try
        {
            var info = await _db.InSystemAsync(ctx => (from o in ctx.Orders.AsNoTracking()
                                                       join a in ctx.CustomerAccounts.AsNoTracking() on o.CustomerAccountId equals a.Id
                                                       join u in ctx.Users.AsNoTracking() on a.UserId equals u.Id
                                                       join t in ctx.Tenants.AsNoTracking() on o.TenantId equals t.Id
                                                       where o.Id == orderId
                                                       select new { u.Email, Store = t.Name }).FirstOrDefaultAsync());
            if (info is null) return;
            await _mailer.SendAsync(info.Email, subject, $"{line}\n\nOrder {number} at {info.Store}.");
        }
        catch (Exception ex) { _log.LogError(ex, "Could not send order status email"); }
    }
}
