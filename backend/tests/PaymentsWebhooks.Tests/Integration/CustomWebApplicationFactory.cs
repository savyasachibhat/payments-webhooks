using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PaymentsWebhooks.Tests.Integration;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _testDatabaseName = $"PaymentsWebhooksTests-{Guid.NewGuid()}";

    /// <summary>A fixed secret so tests can sign their own fake webhook payloads with Stripe's real test helper.</summary>
    public const string TestWebhookSecret = "whsec_test_secret_for_signature_checks_only";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TestDatabaseName"] = _testDatabaseName,
                ["Stripe:WebhookSecret"] = TestWebhookSecret,
            });
        });
    }
}
