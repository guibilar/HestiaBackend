using Hestia.Modules.Finance.Application.Events;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Platform.Events;
using Hestia.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Hestia.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// The finance data, in the schema <c>finance</c> of the Hestia database. The Identity module has the users and the
/// sessions. Each save raises the finance events of the request (<see cref="FinanceEventCollector"/>) as module events:
/// they go to the module outbox in the same save (durable events, T38).
/// </summary>
public class FinanceDbContext : ModuleDbContext
{
    public const string SchemaName = "finance";

    private readonly FinanceEventCollector? _events;

    /// <summary>For the migration tools, the architecture tests, and a test that needs the data only: no events.</summary>
    public FinanceDbContext(DbContextOptions<FinanceDbContext> options) : base(options, SchemaName)
    {
    }

    /// <summary>The host's services use this one: the events of the request go into each save.</summary>
    public FinanceDbContext(DbContextOptions<FinanceDbContext> options, FinanceEventCollector events) : this(options)
    {
        _events = events;
    }

    public DbSet<Transaction> Transactions { get; set; } = null!;
    public DbSet<Budget> Budgets { get; set; } = null!;
    public DbSet<Account> Accounts { get; set; } = null!;
    public DbSet<AccountBalance> AccountBalances { get; set; } = null!;
    public DbSet<Gic> Gics { get; set; } = null!;
    public DbSet<SavingsGoal> SavingsGoals { get; set; } = null!;
    public DbSet<GoalPlanVersion> GoalPlanVersions { get; set; } = null!;
    public DbSet<SavingsRate> SavingsRates { get; set; } = null!;
    public DbSet<SavingsProfile> SavingsProfiles { get; set; } = null!;
    public DbSet<SavingsLimits> SavingsLimits { get; set; } = null!;
    public DbSet<PriceIndex> PriceIndexes { get; set; } = null!;
    public DbSet<Category> Categories { get; set; } = null!;
    public DbSet<Tag> Tags { get; set; } = null!;
    public DbSet<CategoryRule> CategoryRules { get; set; } = null!;
    public DbSet<FlowRule> FlowRules { get; set; } = null!;
    public DbSet<SeedMarker> SeedMarkers { get; set; } = null!;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RaisePendingEvents();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RaisePendingEvents();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// The events that the services raised since the last save become module events of this save. A save that fails
    /// keeps their outbox rows for a later save; a new attempt of a unit of work clears the change tracker
    /// (<see cref="UnitOfWork"/>) and the collector, so it raises its events again, once.
    /// </summary>
    private void RaisePendingEvents()
    {
        foreach (var @event in _events?.TakePending() ?? [])
        {
            RaiseEvent(@event);
        }
    }

    // Enums are stored by name, so reordering or inserting enum members never changes stored data.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<TransactionType>().HaveConversion<string>();
        configurationBuilder.Properties<AccountType>().HaveConversion<string>();
        configurationBuilder.Properties<RegisteredPlan>().HaveConversion<string>();
        configurationBuilder.Properties<Status>().HaveConversion<string>();
        configurationBuilder.Properties<BudgetPeriod>().HaveConversion<string>();
        configurationBuilder.Properties<Flow>().HaveConversion<string>();
        configurationBuilder.Properties<StatementFormat>().HaveConversion<string>();
        configurationBuilder.Properties<GicInterest>().HaveConversion<string>();
        configurationBuilder.Properties<GicKind>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Transaction>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Date).IsRequired();
            // The hash identifies a statement row, so the same purchase may exist once per account.
            entity.HasIndex(t => new { t.AccountId, t.Hash }).IsUnique();
            // An account with transactions can't be deleted: they would come back on the next import.
            entity.HasOne(t => t.Account).WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Restrict);
            // Deleting a category moves its transactions to another one first (see CategoryRepository).
            entity.HasOne(t => t.Category).WithMany().HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
            // Every list, filter and report is by date range and/or sorted by date.
            entity.HasIndex(t => t.Date);
            // Hidden (deleted) transactions exist only for duplicate detection unless a query asks for them
            // with IgnoreQueryFilters.
            entity.HasQueryFilter(t => !t.Hidden);
            // The rows of a GIC. Deleting the GIC removes its own rows and restores the statement rows (GicCash).
            entity.Property(t => t.GicEvent).HasMaxLength(32);
            entity.HasIndex(t => t.GicId);
            entity.HasOne<Gic>().WithMany().HasForeignKey(t => t.GicId).OnDelete(DeleteBehavior.SetNull);
            entity.Property(t => t.Note).HasMaxLength(TextLimits.TransactionNote);
            // Deleting a tag (or a transaction) removes just the pairing.
            entity.HasMany(t => t.Tags).WithMany(t => t.Transactions).UsingEntity("TransactionTags");
        });

        modelBuilder.Entity<Tag>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Name).IsRequired().HasMaxLength(TextLimits.TagName);
            // Case-sensitive here; the service also refuses names differing only in case.
            entity.HasIndex(t => t.Name).IsUnique();
        });

        modelBuilder.Entity<CategoryRule>(entity =>
        {
            entity.HasKey(r => r.Id);
            // Stored upper-case, so this is unique ignoring case.
            entity.Property(r => r.Keyword).IsRequired().HasMaxLength(TextLimits.CategoryRuleKeyword);
            entity.HasIndex(r => r.Keyword).IsUnique();
            // Not unique: renumbering after a move saves rows one by one, which would briefly repeat a position.
            entity.HasIndex(r => r.Position);
            entity.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Name).IsRequired().HasMaxLength(TextLimits.CategoryName);
            // Case-sensitive here; the service also refuses names differing only in case.
            entity.HasIndex(c => c.Name).IsUnique();
            entity.Property(c => c.Color).IsRequired().HasMaxLength(7);
            entity.Ignore(c => c.IsBuiltIn);
            // The categories there were before categories were data; a migration moved the stored transactions,
            // rules and budgets onto them.
            entity.HasData(DefaultCategories.Create());
        });

        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Name).IsRequired().HasMaxLength(TextLimits.AccountName);
            entity.Property(a => a.Plan).HasMaxLength(10).HasDefaultValue(RegisteredPlan.None).HasSentinel(RegisteredPlan.None);
            // Case-sensitive here; the service also refuses names differing only in case.
            entity.HasIndex(a => a.Name).IsUnique();
            // Every database starts with the three accounts there were before accounts were data; a migration
            // moved the existing transactions onto them. They can be renamed, or deleted while empty.
            entity.HasData(
                new Account { Id = Account.DefaultChequingId, Name = "Chequing", Type = AccountType.Chequing, Format = StatementFormat.Cibc },
                new Account { Id = Account.DefaultSavingsId, Name = "Savings", Type = AccountType.Savings, Format = StatementFormat.Cibc },
                new Account { Id = Account.DefaultCreditCardId, Name = "Credit card", Type = AccountType.CreditCard, Format = StatementFormat.Cibc });
        });

        modelBuilder.Entity<AccountBalance>(entity =>
        {
            entity.HasKey(b => b.Id);
            // One balance a day per account: entering another for the day replaces it.
            entity.HasIndex(b => new { b.AccountId, b.Date }).IsUnique();
            // An account can only be deleted while it has no transactions; its balances go with it.
            entity.HasOne(b => b.Account).WithMany().HasForeignKey(b => b.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Gic>(entity =>
        {
            entity.HasKey(g => g.Id);
            entity.Property(g => g.Issuer).IsRequired().HasMaxLength(TextLimits.GicIssuer);
            entity.Property(g => g.Interest).HasMaxLength(24);
            entity.Property(g => g.Kind).HasMaxLength(16);
            entity.Property(g => g.Note).HasMaxLength(TextLimits.GicNote);
            // The ladder reads them by maturity.
            entity.HasIndex(g => g.MaturityDate);
            // An account that holds GICs can't be deleted: delete or move its GICs first.
            entity.HasOne(g => g.Account).WithMany().HasForeignKey(g => g.AccountId).OnDelete(DeleteBehavior.Restrict);
            // A GIC has at most one renewal. A renewal stays when the GIC that it renews is deleted.
            entity.HasIndex(g => g.RenewedFromId).IsUnique();
            entity.HasOne<Gic>().WithMany().HasForeignKey(g => g.RenewedFromId).OnDelete(DeleteBehavior.SetNull);
            // Deleting the cash account is refused while it has transactions; without them, the GIC keeps no cash account.
            entity.HasOne(g => g.CashAccount).WithMany().HasForeignKey(g => g.CashAccountId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<SavingsGoal>().WithMany().HasForeignKey(g => g.GoalId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SavingsGoal>(entity =>
        {
            entity.HasKey(g => g.Id);
            entity.Property(g => g.Name).IsRequired().HasMaxLength(TextLimits.GoalName);
            entity.Property(g => g.Issuer).IsRequired().HasMaxLength(TextLimits.GicIssuer);
        });

        modelBuilder.Entity<GoalPlanVersion>(entity =>
        {
            entity.HasKey(v => v.Id);
            entity.Property(v => v.CalculationId).IsRequired().HasMaxLength(16);
            entity.Property(v => v.Plan).IsRequired();
            entity.HasIndex(v => new { v.GoalId, v.CreatedAt });
            entity.HasOne<SavingsGoal>().WithMany().HasForeignKey(v => v.GoalId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SavingsRate>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Issuer).IsRequired().HasMaxLength(TextLimits.GicIssuer);
            entity.Property(r => r.IssuerKey).IsRequired().HasMaxLength(TextLimits.GicIssuer);
            entity.Property(r => r.Source).HasMaxLength(TextLimits.RateSource);
            // One rate a day for each term of a bank: entering another for the day replaces it.
            entity.HasIndex(r => new { r.IssuerKey, r.TermMonths, r.EffectiveDate }).IsUnique();
        });

        modelBuilder.Entity<SavingsProfile>().HasKey(p => p.Id);

        modelBuilder.Entity<SavingsLimits>(entity =>
        {
            entity.HasKey(l => l.Year);
            entity.Property(l => l.Year).ValueGeneratedNever();
            entity.HasData(new SavingsLimits { Year = 2026, Fhsa = 8_000m, Tfsa = 7_000m, DepositInsurance = 100_000m });
        });

        modelBuilder.Entity<PriceIndex>(entity =>
        {
            // One value a month.
            entity.HasKey(p => p.Month);
            entity.Property(p => p.Value).HasPrecision(9, 3);
        });

        modelBuilder.Entity<FlowRule>(entity =>
        {
            entity.HasKey(r => r.Id);
            // Stored upper-case, so this is unique ignoring case.
            entity.Property(r => r.Keyword).IsRequired().HasMaxLength(TextLimits.FlowRuleKeyword);
            entity.HasIndex(r => r.Keyword).IsUnique();
        });

        modelBuilder.Entity<SeedMarker>(entity =>
        {
            entity.HasKey(m => m.Name);
            entity.Property(m => m.Name).HasMaxLength(64);
        });

        modelBuilder.Entity<Budget>(entity =>
        {
            entity.HasKey(b => b.Id);
            entity.Property(b => b.Name).IsRequired();
            entity.Property(b => b.Description).IsRequired();
            entity.Property(b => b.Status).IsRequired();
            entity.Property(b => b.Merchant).HasMaxLength(TextLimits.BudgetMerchant);
            entity.HasMany(b => b.Transactions)
                .WithOne(t => t.Budget)
                .HasForeignKey(t => t.BudgetId)
                .IsRequired(false);
            entity.HasMany(b => b.Categories)
                .WithOne(c => c.Budget)
                .HasForeignKey(c => c.BudgetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BudgetCategory>(entity =>
        {
            // The category is the key: it is counted by one budget only.
            entity.HasKey(c => c.CategoryId);
            // A deleted category is no longer counted by its budget.
            entity.HasOne(c => c.Category).WithMany().HasForeignKey(c => c.CategoryId).OnDelete(DeleteBehavior.Cascade);
        });

        // The outbox of the finance events (durable events, T38): the table "EventOutbox" in this schema.
        modelBuilder.AddEventOutbox();
    }
}

/// <summary>For `dotnet ef` only: the migrations tools make the context with this factory.</summary>
public class FinanceDbContextDesignTimeFactory : IDesignTimeDbContextFactory<FinanceDbContext>
{
    public FinanceDbContext CreateDbContext(string[] args) =>
        new(HestiaDatabase.DesignTimeOptions<FinanceDbContext>(FinanceDbContext.SchemaName));
}
