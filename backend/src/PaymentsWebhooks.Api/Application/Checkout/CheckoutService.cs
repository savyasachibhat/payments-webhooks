using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PaymentsWebhooks.Api.Application.Abstractions;
using PaymentsWebhooks.Api.Application.Dtos;
using PaymentsWebhooks.Api.Domain.Entities;
using PaymentsWebhooks.Api.Infrastructure.Persistence;

namespace PaymentsWebhooks.Api.Application.Checkout;

public class ProductNotFoundException(int productId) : Exception($"Product {productId} does not exist.");

public class CheckoutService(AppDbContext db, IStripeCheckoutClient stripeClient)
{
    /// <summary>
    /// Creates an order and a Stripe Checkout Session for it. Safe to call again with the
    /// same idempotency key (a network retry, a double-click) - it will not create a second
    /// order or a second Stripe session; it just hands back the first result.
    /// </summary>
    public async Task<CheckoutResponse> CreateCheckoutAsync(CheckoutRequest request, string idempotencyKey, CancellationToken cancellationToken)
    {
        var existing = await db.IdempotentRequests
            .FirstOrDefaultAsync(r => r.IdempotencyKey == idempotencyKey, cancellationToken);

        if (existing is not null)
        {
            return JsonSerializer.Deserialize<CheckoutResponse>(existing.ResponseBodyJson)!;
        }

        var productIds = request.Items.Select(i => i.ProductId).ToList();
        var products = await db.Products
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        foreach (var item in request.Items)
        {
            if (!products.ContainsKey(item.ProductId))
            {
                throw new ProductNotFoundException(item.ProductId);
            }
        }

        var order = new Order
        {
            CustomerName = request.CustomerName,
            CustomerEmail = request.CustomerEmail,
            Currency = products.Values.First().Currency
        };

        foreach (var item in request.Items)
        {
            var product = products[item.ProductId];
            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Quantity = item.Quantity,
                UnitPriceInPaise = product.PriceInPaise
            });
        }

        order.TotalInPaise = order.Items.Sum(i => i.UnitPriceInPaise * i.Quantity);

        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);

        var session = await stripeClient.CreateSessionAsync(order, idempotencyKey, cancellationToken);
        order.StripeCheckoutSessionId = session.SessionId;
        await db.SaveChangesAsync(cancellationToken);

        var response = new CheckoutResponse(order.Id, session.CheckoutUrl, session.SessionId);

        db.IdempotentRequests.Add(new IdempotentRequest
        {
            IdempotencyKey = idempotencyKey,
            Endpoint = "POST /api/checkout",
            OrderId = order.Id,
            ResponseBodyJson = JsonSerializer.Serialize(response)
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another request with the same key won the race and saved first - that's fine,
            // return what it saved instead of ours.
            var saved = await db.IdempotentRequests
                .AsNoTracking()
                .FirstAsync(r => r.IdempotencyKey == idempotencyKey, cancellationToken);
            return JsonSerializer.Deserialize<CheckoutResponse>(saved.ResponseBodyJson)!;
        }

        return response;
    }
}
