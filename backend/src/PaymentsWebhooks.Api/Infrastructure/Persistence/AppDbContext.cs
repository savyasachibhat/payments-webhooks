using Microsoft.EntityFrameworkCore;
using PaymentsWebhooks.Api.Domain.Entities;

namespace PaymentsWebhooks.Api.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents => Set<ProcessedWebhookEvent>();
    public DbSet<IdempotentRequest> IdempotentRequests => Set<IdempotentRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>()
            .HasMany(o => o.Items)
            .WithOne()
            .HasForeignKey(i => i.OrderId);

        modelBuilder.Entity<ProcessedWebhookEvent>()
            .HasIndex(e => e.StripeEventId)
            .IsUnique();

        modelBuilder.Entity<IdempotentRequest>()
            .HasIndex(r => r.IdempotencyKey)
            .IsUnique();

        modelBuilder.Entity<Product>().HasData(
            new Product { Id = 1, Name = "Handloom Cotton Kurta", Description = "Breathable handwoven cotton kurta, perfect for daily wear.", PriceInPaise = 129900 },
            new Product { Id = 2, Name = "Darjeeling Tea Gift Box", Description = "First-flush Darjeeling tea leaves in a wooden gift box.", PriceInPaise = 89900 },
            new Product { Id = 3, Name = "Brass Diya Set (Pack of 6)", Description = "Hand-cast brass diyas for festive lighting.", PriceInPaise = 64900 },
            new Product { Id = 4, Name = "Jaipur Blue Pottery Vase", Description = "Hand-painted blue pottery vase from Jaipur artisans.", PriceInPaise = 199900 }
        );
    }
}
