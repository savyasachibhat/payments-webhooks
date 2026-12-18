namespace PaymentsWebhooks.Api.Models.Entities;

/// <summary>
/// If a client's checkout request times out, they'll naturally retry it. Without this,
/// a retry would create a second order and a second Stripe session for the same purchase.
/// The client sends an Idempotency-Key header; the first request with a given key does the
/// real work and saves its response here, and every later request with that same key just
/// gets the saved response back instead of doing the work again.
/// </summary>
public class IdempotentRequest
{
    public int Id { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string Endpoint { get; set; }
    public int OrderId { get; set; }

    /// <summary>The JSON response body we returned the first time, replayed on every retry.</summary>
    public required string ResponseBodyJson { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
