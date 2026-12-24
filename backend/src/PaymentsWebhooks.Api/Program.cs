using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.OpenApi;
using PaymentsWebhooks.Api.Application.Abstractions;
using PaymentsWebhooks.Api.Application.Checkout;
using PaymentsWebhooks.Api.Application.Webhooks;
using PaymentsWebhooks.Api.HealthChecks;
using PaymentsWebhooks.Api.Infrastructure.Persistence;
using PaymentsWebhooks.Api.Infrastructure.Payments;
using PaymentsWebhooks.Api.Middleware;
using PaymentsWebhooks.Api.Options;
using Serilog;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, loggerConfig) =>
{
    loggerConfig
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("ServiceName", "PaymentsWebhooks.Api")
        .MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
        .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning);

    if (context.Configuration.GetValue<bool>("Logging:UseJson"))
    {
        loggerConfig.WriteTo.Console(new CompactJsonFormatter());
    }
    else
    {
        loggerConfig.WriteTo.Console(
            outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [Corr:{CorrelationId}] [Trace:{TraceId}] {Message:lj}{NewLine}{Exception}");
    }
});

var isTesting = builder.Environment.IsEnvironment("Testing");
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

if (isTesting)
{
    var testDatabaseName = builder.Configuration["TestDatabaseName"] ?? Guid.NewGuid().ToString();
    builder.Services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(testDatabaseName));
}
else
{
    builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
}

builder.Services.Configure<StripeOptions>(builder.Configuration.GetSection(StripeOptions.SectionName));

builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database")
    .AddCheck<StripeConfigurationHealthCheck>("stripe-configuration");

builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<WebhookService>();

// The webhook signature check is always real - that's the whole point of this project.
// Only the outbound "create a Checkout Session" call (which needs a live Stripe key and a
// real network call) gets swapped out for a fake one in tests.
builder.Services.AddScoped<IStripeWebhookVerifier, StripeWebhookVerifier>();

if (isTesting)
{
    builder.Services.AddScoped<IStripeCheckoutClient, FakeStripeCheckoutClient>();
}
else
{
    // Resilience (Polly, via Microsoft.Extensions.Http.Resilience): without this, a single
    // dropped connection or a transient Stripe 5xx/429 fails the whole checkout request
    // immediately - the customer sees an error for something that would have self-healed a
    // second later. Retry only covers genuinely transient conditions (429 rate-limit, 5xx,
    // network-level failures); any other 4xx (bad request, invalid API key, etc.) is a
    // permanent error and is correctly left alone - retrying it would just waste the retry
    // budget and delay the real failure the caller needs to see.
    builder.Services.AddHttpClient("Stripe", client =>
    {
        client.BaseAddress = new Uri("https://api.stripe.com/");
        client.Timeout = TimeSpan.FromSeconds(20);
    })
    .AddResilienceHandler("stripe-pipeline", StripeResiliencePipeline.Configure);

    builder.Services.AddScoped<IStripeCheckoutClient, StripeCheckoutClient>();
}

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Payments & Webhooks", Version = "v1" }));

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy
        .WithOrigins("http://localhost:4200")
        .AllowAnyHeader()
        .AllowAnyMethod()));

var app = builder.Build();

if (isTesting)
{
    // The InMemory provider never runs migrations, so the seeded product catalog (HasData)
    // only shows up once EnsureCreated() has materialized the model - unlike the SqlServer
    // branch above, where Migrate() already does this as part of applying migrations.
    using var seedScope = app.Services.CreateScope();
    seedScope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
}
else
{
    // This used to run as a top-level statement before builder.Build(), with its own
    // manually-constructed AppDbContext. That ran Migrate() against the real database every
    // time *any* `dotnet ef` command executed, not just `dotnet run` - the EF CLI's design-time
    // tooling builds the app's host to discover the DbContext, which executes every top-level
    // statement that precedes builder.Build() along the way. `dotnet ef migrations add`,
    // `migrations remove`, even the read-only `migrations list` were all silently applying
    // pending migrations as a side effect (confirmed: a throwaway migration ended up applied to
    // the real LocalDB purely from running `migrations add` and `migrations list`, never
    // `database update`). Moving this after Build() avoids it - EF's host-factory resolver stops
    // execution as soon as Build() is called, so nothing after this point runs during `dotnet ef`
    // commands, only during a real `dotnet run`/`dotnet exec`.
    try
    {
        using var migrationScope = app.Services.CreateScope();
        migrationScope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Warning: could not migrate the database before startup: {ex.Message}");
    }
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors();

app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = JsonHealthCheckWriter.WriteResponse });

app.MapControllers();

app.Run();

public partial class Program;
