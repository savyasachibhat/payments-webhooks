using PaymentsWebhooks.Api.Application.Abstractions;
using PaymentsWebhooks.Api.Domain.Entities;

namespace PaymentsWebhooks.Api.Infrastructure.Payments;

/// <summary>
/// Stands in for Stripe during tests, so the test suite never needs a live network call or
/// a real Stripe key. It still returns a realistic-looking, unique session id per call so
/// tests can check that two different checkouts get two different sessions, and that a
/// retried checkout (same idempotency key) does not call this a second time at all.
/// </summary>
public class FakeStripeCheckoutClient : IStripeCheckoutClient
{
    public List<string> IdempotencyKeysSeen { get; } = [];

    public Task<StripeCheckoutSession> CreateSessionAsync(Order order, string idempotencyKey, CancellationToken cancellationToken)
    {
        IdempotencyKeysSeen.Add(idempotencyKey);

        var fakeSessionId = $"cs_test_fake_{order.Id}_{Guid.NewGuid():N}";
        var fakeUrl = $"https://checkout.stripe.com/fake/{fakeSessionId}";

        return Task.FromResult(new StripeCheckoutSession(fakeSessionId, fakeUrl));
    }
}
