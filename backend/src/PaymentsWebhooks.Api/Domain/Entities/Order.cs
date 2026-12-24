namespace PaymentsWebhooks.Api.Domain.Entities;

public enum OrderStatus
{
    Pending,
    Paid,
    Failed,
    Cancelled
}

public class Order
{
    public int Id { get; set; }
    public required string CustomerName { get; set; }
    public required string CustomerEmail { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public long TotalInPaise { get; set; }
    public string Currency { get; set; } = "inr";

    /// <summary>The Stripe Checkout Session tied to this order, once one has been created.</summary>
    public string? StripeCheckoutSessionId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }

    public List<OrderItem> Items { get; set; } = [];
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public required string ProductName { get; set; }
    public int Quantity { get; set; }

    /// <summary>Price per unit at the time of purchase, so later catalog price changes don't rewrite history.</summary>
    public long UnitPriceInPaise { get; set; }
}
