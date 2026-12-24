using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaymentsWebhooks.Api.Application.Dtos;
using PaymentsWebhooks.Api.Infrastructure.Persistence;

namespace PaymentsWebhooks.Api.Controllers;

[ApiController]
[Route("api/orders")]
public class OrdersController(AppDbContext db) : ControllerBase
{
    [HttpGet("{orderId:int}")]
    public async Task<ActionResult<OrderStatusResponse>> GetStatus(int orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        if (order is null)
        {
            return NotFound();
        }

        return Ok(new OrderStatusResponse(
            order.Id,
            order.Status.ToString(),
            order.TotalInPaise,
            order.Currency,
            order.CreatedAt,
            order.PaidAt));
    }
}
