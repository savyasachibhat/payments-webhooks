namespace PaymentsWebhooks.Api.Domain.Entities;

/// <summary>
/// Stripe can send the same webhook event more than once (it retries if it doesn't get a
/// fast 200 OK). We remember every event id we've already handled so a repeat delivery
/// is a safe no-op instead of double-processing a payment.
/// </summary>
public class ProcessedWebhookEvent
{
    public int Id { get; set; }
    public required string StripeEventId { get; set; }
    public required string EventType { get; set; }
    public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
}
