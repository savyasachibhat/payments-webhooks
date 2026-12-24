using Microsoft.AspNetCore.Mvc;
using PaymentsWebhooks.Api.Application.Checkout;
using PaymentsWebhooks.Api.Application.Dtos;

namespace PaymentsWebhooks.Api.Controllers;

[ApiController]
[Route("api/checkout")]
public class CheckoutController(CheckoutService checkoutService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CheckoutResponse>> Create(
        [FromBody] CheckoutRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Problem(
                title: "Missing Idempotency-Key header",
                detail: "Send a unique Idempotency-Key header with every checkout request so a retry doesn't create a duplicate order.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var response = await checkoutService.CreateCheckoutAsync(request, idempotencyKey, cancellationToken);
            return Ok(response);
        }
        catch (ProductNotFoundException ex)
        {
            return Problem(title: "Unknown product", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
