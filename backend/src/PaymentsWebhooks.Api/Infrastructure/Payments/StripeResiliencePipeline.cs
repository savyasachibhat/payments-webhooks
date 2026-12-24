using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Timeout;

namespace PaymentsWebhooks.Api.Infrastructure.Payments;

/// <summary>
/// The retry + circuit breaker + timeout pipeline for the "Stripe" HttpClient, factored out of
/// Program.cs so the exact same configuration can be exercised directly in a test (see
/// StripeResilienceTests) instead of a hand-copied duplicate that could silently drift from
/// what's actually registered at startup.
/// </summary>
public static class StripeResiliencePipeline
{
    public static void Configure(ResiliencePipelineBuilder<HttpResponseMessage> pipelineBuilder)
    {
        // Retry only covers genuinely transient conditions (429 rate-limit, 5xx, network-level
        // failures); any other 4xx (bad request, invalid API key, etc.) is a permanent error
        // and is correctly left alone - retrying it would just waste the retry budget and
        // delay the real failure the caller needs to see.
        var transientPredicate = new PredicateBuilder<HttpResponseMessage>()
            .Handle<HttpRequestException>()
            .Handle<TimeoutRejectedException>()
            .HandleResult(response =>
                response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500);

        pipelineBuilder.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            Delay = TimeSpan.FromMilliseconds(300),
            ShouldHandle = transientPredicate,
        });

        pipelineBuilder.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 4,
            SamplingDuration = TimeSpan.FromSeconds(10),
            BreakDuration = TimeSpan.FromSeconds(15),
            ShouldHandle = transientPredicate,
        });

        // Per-attempt timeout: bounds how long a single attempt can hang before the
        // retry/circuit-breaker logic above gets a chance to act.
        pipelineBuilder.AddTimeout(TimeSpan.FromSeconds(5));
    }
}
