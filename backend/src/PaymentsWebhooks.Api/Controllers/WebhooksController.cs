using Microsoft.AspNetCore.Mvc;
using PaymentsWebhooks.Api.Application.Abstractions;
using PaymentsWebhooks.Api.Application.Webhooks;
using Stripe;

namespace PaymentsWebhooks.Api.Controllers;

[ApiController]
[Route("api/webhooks")]
public class WebhooksController(
    IStripeWebhookVerifier webhookVerifier,
    WebhookService webhookService,
    ILogger<WebhooksController> logger) : ControllerBase
{
    [HttpPost("stripe")]
    public async Task<IActionResult> Stripe(CancellationToken cancellationToken)
    {
        var json = await new StreamReader(Request.Body).ReadToEndAsync(cancellationToken);
        var signatureHeader = Request.Headers["Stripe-Signature"].ToString();

        Event stripeEvent;
        try
        {
            stripeEvent = webhookVerifier.ConstructEvent(json, signatureHeader);
        }
        catch (StripeException ex)
        {
            logger.LogWarning(ex, "Rejected a webhook call with an invalid Stripe signature.");
            return BadRequest(new { error = "Invalid signature." });
        }

        await webhookService.HandleEventAsync(stripeEvent, cancellationToken);

        // Stripe just needs a fast 200 - it has nothing useful to do with a response body.
        return Ok();
    }
}
