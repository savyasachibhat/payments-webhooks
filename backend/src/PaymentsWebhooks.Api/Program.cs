using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using PaymentsWebhooks.Api.Data;
using PaymentsWebhooks.Api.Options;
using PaymentsWebhooks.Api.Services;

var builder = WebApplication.CreateBuilder(args);

var isTesting = builder.Environment.IsEnvironment("Testing");
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

if (!isTesting)
{
    try
    {
        using var bootstrapContext = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connectionString).Options);
        bootstrapContext.Database.Migrate();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Warning: could not migrate the database before startup: {ex.Message}");
    }
}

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

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors();

app.MapControllers();

app.Run();

public partial class Program;
