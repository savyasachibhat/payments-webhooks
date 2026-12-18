namespace PaymentsWebhooks.Api.Models.Entities;

public class Product
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }

    /// <summary>Price in the smallest currency unit (paise), same convention Stripe itself uses.</summary>
    public long PriceInPaise { get; set; }
    public string Currency { get; set; } = "inr";
}
