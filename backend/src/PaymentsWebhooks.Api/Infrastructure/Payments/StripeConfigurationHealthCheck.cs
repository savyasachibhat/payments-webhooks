using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using PaymentsWebhooks.Api.Options;

namespace PaymentsWebhooks.Api.Infrastructure.Payments;

/// <summary>
/// There's no live Stripe account connected to this portfolio project (SecretKey/WebhookSecret
/// are deliberately left blank - see appsettings.json), so a real reachability probe against
/// Stripe's API would always report "down" here regardless of Stripe's actual status, which
/// would be misleading. A configuration check is the honest version of this: it reports
/// Degraded (not Unhealthy - the rest of the API, e.g. browsing products, still works fine)
/// specifically when checkout/webhook processing can't function because the keys aren't set,
/// which is exactly the real condition an operator would want surfaced.
/// </summary>
public class StripeConfigurationHealthCheck(IOptions<StripeOptions> stripeOptions) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var options = stripeOptions.Value;
        var missing = new List<string>();

        if (string.IsNullOrWhiteSpace(options.SecretKey))
        {
            missing.Add("Stripe:SecretKey");
        }

        if (string.IsNullOrWhiteSpace(options.WebhookSecret))
        {
            missing.Add("Stripe:WebhookSecret");
        }

        var result = missing.Count == 0
            ? HealthCheckResult.Healthy("Stripe keys are configured.")
            : HealthCheckResult.Degraded($"Checkout and webhook processing are disabled - missing: {string.Join(", ", missing)}.");

        return Task.FromResult(result);
    }
}
