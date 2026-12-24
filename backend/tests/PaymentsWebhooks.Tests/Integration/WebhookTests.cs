using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentsWebhooks.Api.Application.Dtos;
using PaymentsWebhooks.Api.Domain.Entities;
using PaymentsWebhooks.Api.Infrastructure.Persistence;

namespace PaymentsWebhooks.Tests.Integration;

public class WebhookTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public WebhookTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<(int OrderId, string SessionId)> CreatePendingOrder()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(
                "Ananya Iyer", "ananya.iyer@example.com", [new CheckoutItemRequest(2, 1)]))
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await _client.SendAsync(request);
        var body = (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!;
        return (body.OrderId, body.StripeSessionId);
    }

    private HttpRequestMessage BuildWebhookRequest(string json, string signatureHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Stripe-Signature", signatureHeader);
        return request;
    }

    [Fact]
    public async Task ValidlySignedCheckoutCompletedEvent_MarksTheMatchingOrderAsPaid()
    {
        var (orderId, sessionId) = await CreatePendingOrder();
        var (json, signature) = StripeTestEvents.CheckoutSessionCompleted(
            eventId: $"evt_{Guid.NewGuid():N}", sessionId, CustomWebApplicationFactory.TestWebhookSecret);

        var response = await _client.SendAsync(BuildWebhookRequest(json, signature));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var order = await db.Orders.FirstAsync(o => o.Id == orderId);

        order.Status.Should().Be(OrderStatus.Paid);
        order.PaidAt.Should().NotBeNull();
    }

    [Fact]
    public async Task WebhookWithAnInvalidSignature_IsRejectedAndDoesNotTouchTheOrder()
    {
        var (orderId, sessionId) = await CreatePendingOrder();
        var (json, _) = StripeTestEvents.CheckoutSessionCompleted(
            eventId: $"evt_{Guid.NewGuid():N}", sessionId, CustomWebApplicationFactory.TestWebhookSecret);

        var response = await _client.SendAsync(BuildWebhookRequest(json, "t=1,v1=not_a_real_signature"));
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var order = await db.Orders.FirstAsync(o => o.Id == orderId);
        order.Status.Should().Be(OrderStatus.Pending);
    }

    [Fact]
    public async Task TheSameEventIdDeliveredTwice_IsOnlyRecordedAsProcessedOnce()
    {
        var (_, sessionId) = await CreatePendingOrder();
        var eventId = $"evt_{Guid.NewGuid():N}";
        var (json, signature) = StripeTestEvents.CheckoutSessionCompleted(eventId, sessionId, CustomWebApplicationFactory.TestWebhookSecret);

        var first = await _client.SendAsync(BuildWebhookRequest(json, signature));
        var second = await _client.SendAsync(BuildWebhookRequest(json, signature));

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var processedCount = await db.ProcessedWebhookEvents.CountAsync(e => e.StripeEventId == eventId);

        processedCount.Should().Be(1);
    }

}
