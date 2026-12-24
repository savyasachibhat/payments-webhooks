using System.ComponentModel.DataAnnotations;

namespace PaymentsWebhooks.Api.Application.Dtos;

public record CheckoutItemRequest(
    [Required] int ProductId,
    [Range(1, 100)] int Quantity
);

public record CheckoutRequest(
    [Required, MinLength(1)] string CustomerName,
    [Required, EmailAddress] string CustomerEmail,
    [Required, MinLength(1)] List<CheckoutItemRequest> Items
);

public record CheckoutResponse(
    int OrderId,
    string CheckoutUrl,
    string StripeSessionId
);

public record ProductResponse(
    int Id,
    string Name,
    string Description,
    long PriceInPaise,
    string Currency
);

public record OrderStatusResponse(
    int OrderId,
    string Status,
    long TotalInPaise,
    string Currency,
    DateTime CreatedAt,
    DateTime? PaidAt
);
