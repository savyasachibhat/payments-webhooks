using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PaymentsWebhooks.Api.Application.Webhooks;
using PaymentsWebhooks.Api.Domain.Entities;
using PaymentsWebhooks.Api.Infrastructure.Persistence;
using Stripe;

namespace PaymentsWebhooks.Tests.Integration;

/// <summary>
/// WebhookTests (the HTTP-level suite) runs against the InMemory EF provider, which does not
/// enforce unique indexes across separate SaveChanges calls - confirmed by running the
/// concurrent-delivery scenario there: both requests' "have I seen this event?" checks passed
/// and two ProcessedWebhookEvent rows were written, even with the catch (DbUpdateException) fix
/// in place, because InMemory never throws it. That's a real gap between the test double and
/// the real SqlServer database this project runs against in production (SqlServer does enforce
/// the unique index). Sqlite is used here instead specifically because it's a real relational
/// engine that enforces unique constraints the same way SqlServer does, so this test actually
/// proves the fix in WebhookService.HandleEventAsync's try/catch works - the InMemory-backed
/// HTTP tests could not.
/// </summary>
public class WebhookServiceConcurrencyTests
{
    // A named, shared-cache Sqlite in-memory database (rather than the default private
    // "DataSource=:memory:") so that two independent SqliteConnections - one per simulated
    // concurrent request, exactly like two real requests would each get their own SqlServer
    // connection in production - see and lock against the same data. A single connection
    // object shared between two DbContexts would not reproduce real connection-level
    // contention; two genuinely separate connections, driven from two real OS threads via
    // Task.Run, do.
    private static async Task<(string ConnectionString, SqliteConnection KeepAliveConnection, int OrderId)> SetUpDatabaseWithPendingOrderAsync()
    {
        var connectionString = $"DataSource=file:{Guid.NewGuid():N}?mode=memory&cache=shared";

        // Sqlite drops a shared-cache in-memory database the moment its last connection
        // closes - this connection's only job is to stay open for the test's duration so the
        // database isn't torn down between the setup, the two concurrent contexts, and the
        // final verification.
        var keepAliveConnection = new SqliteConnection(connectionString);
        await keepAliveConnection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
        await using var setup = new AppDbContext(options);
        await setup.Database.EnsureCreatedAsync();
        var order = new Order
        {
            CustomerName = "Rohan Verma",
            CustomerEmail = "rohan.verma@example.com",
            StripeCheckoutSessionId = "cs_test_concurrency",
            TotalInPaise = 100,
        };
        setup.Orders.Add(order);
        await setup.SaveChangesAsync();

        return (connectionString, keepAliveConnection, order.Id);
    }

    [Fact]
    public async Task TheSameEventDeliveredConcurrently_NeitherCallThrows_AndItIsRecordedOnce()
    {
        var (connectionString, keepAliveConnection, orderId) = await SetUpDatabaseWithPendingOrderAsync();
        await using var _ = keepAliveConnection;

        var (json, _) = StripeTestEvents.CheckoutSessionCompleted(
            eventId: "evt_concurrency_test", sessionId: "cs_test_concurrency", secret: "whsec_unused_here");

        // Genuinely separate connections and real OS threads (Task.Run, not just Task.WhenAll
        // on in-process async methods) - Sqlite's own ADO.NET provider mostly completes
        // "async" calls synchronously, so two Task.WhenAll'd in-process calls do not reliably
        // interleave at all (confirmed: an earlier version of this test using one shared
        // connection and plain async calls passed even with the WebhookService fix reverted,
        // because the two calls simply ran back-to-back rather than racing). Task.Run forces
        // real thread-pool parallelism, and Sqlite's real connection-level locking then
        // produces a genuine race on the shared-cache database, the same way two concurrent
        // requests against a real SqlServer would race.
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;

        var bothCalls = async () => await Task.WhenAll(
            Task.Run(async () =>
            {
                await using var db = new AppDbContext(options);
                await new WebhookService(db).HandleEventAsync(EventUtility.ParseEvent(json), CancellationToken.None);
            }),
            Task.Run(async () =>
            {
                await using var db = new AppDbContext(options);
                await new WebhookService(db).HandleEventAsync(EventUtility.ParseEvent(json), CancellationToken.None);
            }));

        await bothCalls.Should().NotThrowAsync("the loser of the race must be treated as a harmless duplicate, not crash");

        var verifyOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
        await using var verify = new AppDbContext(verifyOptions);
        var processedCount = await verify.ProcessedWebhookEvents.CountAsync(e => e.StripeEventId == "evt_concurrency_test");
        processedCount.Should().Be(1);

        var order = await verify.Orders.FirstAsync(o => o.Id == orderId);
        order.Status.Should().Be(OrderStatus.Paid);
    }
}
