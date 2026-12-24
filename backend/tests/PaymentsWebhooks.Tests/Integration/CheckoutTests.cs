using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentsWebhooks.Api.Application.Dtos;
using PaymentsWebhooks.Api.Domain.Entities;
using PaymentsWebhooks.Api.Infrastructure.Persistence;

namespace PaymentsWebhooks.Tests.Integration;

public class CheckoutTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public CheckoutTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static CheckoutRequest SampleRequest() => new(
        "Priya Sharma",
        "priya.sharma@example.com",
        [new CheckoutItemRequest(1, 2)]);

    [Fact]
    public async Task CreateCheckout_ReturnsSessionAndCreatesPendingOrder()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/checkout")
        {
            Content = JsonContent.Create(SampleRequest())
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<CheckoutResponse>();
        body!.CheckoutUrl.Should().NotBeNullOrWhiteSpace();
        body.StripeSessionId.Should().NotBeNullOrWhiteSpace();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var order = await db.Orders.Include(o => o.Items).FirstAsync(o => o.Id == body.OrderId);

        order.Status.Should().Be(OrderStatus.Pending);
        order.StripeCheckoutSessionId.Should().Be(body.StripeSessionId);
        order.Items.Should().ContainSingle(i => i.ProductId == 1 && i.Quantity == 2);
    }

    [Fact]
    public async Task CreateCheckout_RetriedWithSameIdempotencyKey_ReturnsSameOrderInsteadOfCreatingANewOne()
    {
        var idempotencyKey = Guid.NewGuid().ToString();

        async Task<CheckoutResponse> Post()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/checkout")
            {
                Content = JsonContent.Create(SampleRequest())
            };
            request.Headers.Add("Idempotency-Key", idempotencyKey);
            var response = await _client.SendAsync(request);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!;
        }

        var first = await Post();
        var second = await Post();

        second.OrderId.Should().Be(first.OrderId);
        second.StripeSessionId.Should().Be(first.StripeSessionId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Orders.CountAsync(o => o.Id == first.OrderId)).Should().Be(1);
    }

    [Fact]
    public async Task CreateCheckout_WithoutIdempotencyKeyHeader_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/checkout", SampleRequest());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateCheckout_WithUnknownProductId_ReturnsBadRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(
                "Rohan Verma", "rohan.verma@example.com", [new CheckoutItemRequest(9999, 1)]))
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
