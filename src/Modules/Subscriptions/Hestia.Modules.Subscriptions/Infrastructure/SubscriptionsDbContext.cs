using Hestia.Modules.Subscriptions.Contracts;
using Hestia.Modules.Subscriptions.Domain;
using Hestia.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Hestia.Modules.Subscriptions.Infrastructure;

public class SubscriptionsDbContext(DbContextOptions<SubscriptionsDbContext> options) : ModuleDbContext(options, SchemaName)
{
    public const string SchemaName = "subscriptions";

    public DbSet<SubscriptionChoice> Choices => Set<SubscriptionChoice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SubscriptionChoice>(choice =>
        {
            choice.ToTable("Choices");
            choice.HasKey(c => c.Id);
            choice.Property(c => c.PaymentId).HasMaxLength(SubscriptionChoice.PaymentIdLength).IsRequired();
            choice.Property(c => c.Key).HasMaxLength(SubscriptionChoice.MaxKeyLength).IsRequired();
            choice.Property(c => c.Decision).HasConversion<string>().HasMaxLength(20);
            choice.Property(c => c.Name).HasMaxLength(SubscriptionLimits.MaxNameLength);
            choice.Property(c => c.Notes).HasMaxLength(SubscriptionLimits.MaxNotesLength);
            choice.HasIndex(c => c.PaymentId).IsUnique();
        });
    }
}

/// <summary>For `dotnet ef` only: the migrations tools make the context with this factory.</summary>
public class SubscriptionsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SubscriptionsDbContext>
{
    public SubscriptionsDbContext CreateDbContext(string[] args) =>
        new(HestiaDatabase.DesignTimeOptions<SubscriptionsDbContext>(SubscriptionsDbContext.SchemaName));
}
