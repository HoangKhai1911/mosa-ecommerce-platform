using Ecom.Api.Common;
using Ecom.Api.Payments;
using Ecom.Api.Storefront;
using Ecom.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Ecom.Api.Orders;

/// <summary>Staff side. Not tied to an active store: an owner may still need to settle orders of a suspended store.</summary>
[ApiController]
[Route("api/orders")]
public sealed class StaffOrdersController : ControllerBase
{
    private readonly OrdersService _orders;
    private readonly OrderNotifier _notify;
    public StaffOrdersController(OrdersService orders, OrderNotifier notify) { _orders = orders; _notify = notify; }

    [HttpGet, RequirePermissions("order.read")]
    public async Task<IActionResult> List([FromQuery] OrderStatus? status, [FromQuery] string? q, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _orders.ListAsync(User.RequireTenantId(), status, q, page, pageSize, ct));

    [HttpGet("{id:guid}"), RequirePermissions("order.read")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await _orders.GetAsync(User.RequireTenantId(), id, ct));

    [HttpPost("{id:guid}/transition"), RequirePermissions("order.update")]
    public async Task<IActionResult> Transition(Guid id, TransitionOrderRequest dto, CancellationToken ct)
    {
        var order = await _orders.TransitionAsync(User.RequireTenantId(), User.UserId(), id, dto.Status, ct);
        await _notify.NotifyAsync(User.RequireTenantId(), id, order.Number, dto.Status);
        return Ok(order);
    }
}

/// <summary>Customer side: cart, checkout and own orders. Requires a customer token for an Active store.</summary>
[ApiController]
[Route("api")]
[RequireCustomer, RequireActiveTenant]
public sealed class CustomerShopController : ControllerBase
{
    private readonly CartService _cart;
    private readonly CheckoutService _checkout;
    private readonly OrdersService _orders;
    private readonly PaymentsService _payments;

    public CustomerShopController(CartService cart, CheckoutService checkout, OrdersService orders, PaymentsService payments)
    {
        _payments = payments;
        _cart = cart;
        _checkout = checkout;
        _orders = orders;
    }

    [HttpGet("cart")]
    public async Task<IActionResult> GetCart(CancellationToken ct) => Ok(await _cart.GetAsync(User.RequireTenantId(), User.UserId(), ct));

    [HttpPut("cart/items")]
    public async Task<IActionResult> SetItem(SetCartItemRequest dto, CancellationToken ct) =>
        Ok(await _cart.SetItemAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpDelete("cart")]
    public async Task<IActionResult> Clear(CancellationToken ct)
    {
        await _cart.ClearAsync(User.RequireTenantId(), User.UserId(), ct);
        return NoContent();
    }

    [HttpPost("checkout/quote")]
    public async Task<IActionResult> Quote(QuoteRequest dto, CancellationToken ct) =>
        Ok(await _checkout.QuoteAsync(User.RequireTenantId(), User.UserId(), dto.CouponCode, dto.PointsToRedeem, ct));

    [HttpPost("checkout")]
    public async Task<IActionResult> Place(PlaceOrderRequest dto, CancellationToken ct) =>
        Ok(await _checkout.PlaceAsync(User.RequireTenantId(), User.UserId(), dto, ct));

    [HttpGet("my/orders")]
    public async Task<IActionResult> MyOrders([FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        Ok(await _orders.ListMineAsync(User.RequireTenantId(), User.UserId(), page, pageSize, ct));

    [HttpGet("my/orders/{id:guid}")]
    public async Task<IActionResult> MyOrder(Guid id, CancellationToken ct) =>
        Ok(await _orders.GetMineAsync(User.RequireTenantId(), User.UserId(), id, ct));

    [HttpPost("my/orders/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) =>
        Ok(await _orders.CancelMineAsync(User.RequireTenantId(), User.UserId(), id, ct));

    /// <summary>Starts an online payment attempt for a pending online order and returns the gateway page to redirect to.</summary>
    [HttpPost("my/orders/{id:guid}/pay")]
    public async Task<IActionResult> Pay(Guid id, StartPaymentRequest dto, CancellationToken ct) =>
        Ok(await _payments.StartAsync(User.RequireTenantId(), User.UserId(), id, dto.Provider,
            HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1", ct));
}
