using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hestia.Modules.Finance.Tests;

/// <summary>Duplicate detection, budget totals and input validation.</summary>
public class DataIntegrityTests
{
    private static bool OnPostgres => TestDatabase.OnPostgres;

    private static object ManualTransaction(
        AccountType account = AccountType.CreditCard, string? transactionType = "Debit", string? categoryId = null,
        decimal amount = 16.99m, string? date = "2026-09-10", int? flow = null) => new
    {
        date, description = "NETFLIX", amount, categoryId = categoryId ?? DefaultCategories.Dining.ToString(), transactionType, flow,
        accountId = TestAccounts.Id(account)
    };

    // ---- Duplicates

    [Fact]
    public async Task Import_SamePurchaseOnAnotherAccount_IsNotADuplicate()
    {
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();
        const string csv = "2026-01-03,NETFLIX.COM,16.99,";

        var creditCard = await (await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(csv, "CreditCard")))
            .ReadAsync<ImportResultDto>();
        var savings = await (await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(csv, "Savings")))
            .ReadAsync<ImportResultDto>();
        var savingsAgain = await (await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(csv, "Savings")))
            .ReadAsync<ImportResultDto>();

        Assert.Equal(1, creditCard.Added);
        Assert.Equal(1, savings.Added);
        Assert.Equal((0, 1), (savingsAgain.Added, savingsAgain.Skipped));
        var accounts = await factory.QueryAsync(db => db.Transactions.Select(t => t.AccountId).ToListAsync());
        Assert.Equal(2, accounts.Count);
        Assert.Equal([Account.DefaultCreditCardId, Account.DefaultSavingsId], accounts.ToHashSet());
    }

    [Fact]
    public async Task CreateTransaction_DuplicateIsPerAccount()
    {
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();

        var first = await client.PostAsJsonAsync("/api/Transaction", ManualTransaction());
        var otherAccount = await client.PostAsJsonAsync("/api/Transaction", ManualTransaction(account: AccountType.Chequing));
        var duplicate = await client.PostAsJsonAsync("/api/Transaction", ManualTransaction());

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, otherAccount.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Import_ConcurrentUploadsOfTheSameStatement_StoreEachRowOnce()
    {
        // Only PostgreSQL enforces the unique index that settles the race.
        Assert.SkipUnless(OnPostgres, "Needs PostgreSQL: set HESTIA_TEST_POSTGRES (e.g. to \"container\").");
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();
        var csv = string.Join('\n', Enumerable.Range(1, 150).Select(i => $"2026-01-{1 + i % 28:00},SHOP {i},{i}.00,"));

        var responses = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => client.PostAsync("/api/Transaction/Import", ImportTests.Statement(csv))));
        var results = await Task.WhenAll(responses.Select(r => r.ReadAsync<ImportResultDto>()));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(150, results.Sum(r => r.Added));
        Assert.Equal(150, await factory.QueryAsync(db => db.Transactions.CountAsync()));
    }

    [Fact]
    public async Task Balances_SetAtTheSameMomentForOneDay_AllSucceed_AndStayOneRow()
    {
        // Only PostgreSQL enforces the one-a-day unique index that settles the race.
        Assert.SkipUnless(OnPostgres, "Needs PostgreSQL: set HESTIA_TEST_POSTGRES (e.g. to \"container\").");
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();
        var url = $"/api/Accounts/{Account.DefaultSavingsId}/Balances";

        var responses = await Task.WhenAll(Enumerable.Range(1, 8)
            .Select(i => client.PostAsJsonAsync(url, new { date = "2026-01-05", amount = i * 100m })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await factory.QueryAsync(db => db.AccountBalances.CountAsync()));
    }

    [Fact]
    public async Task Balance_StoredFirstByAnotherRequest_IsChanged_InsideTheChangesTransaction()
    {
        Assert.SkipUnless(OnPostgres, "Needs PostgreSQL: set HESTIA_TEST_POSTGRES (e.g. to \"container\").");
        var events = new RecordedEvents();
        var race = new StoreTheBalanceFirst();
        await using var factory = new FinanceApiFactory(services =>
        {
            events.Register(services);
            services.ConfigureDbContext<FinanceDbContext>(options => options.AddInterceptors(race));
        });
        var client = factory.CreateClient();
        race.ConnectionString = factory.ConnectionString;

        var response = await client.PostAsJsonAsync($"/api/Accounts/{Account.DefaultSavingsId}/Balances", new { date = "2026-01-05", amount = 250m });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(race.Done);
        Assert.Equal([250m], await factory.QueryAsync(db => db.AccountBalances.Select(b => b.Amount).ToListAsync()));
    }

    // ---- Budget totals

    [Fact]
    public async Task Budget_LinkedRefundReducesSpent()
    {
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();
        var budgetId = Guid.NewGuid();
        await factory.SeedAsync(db =>
        {
            db.Budgets.Add(new Budget { Id = budgetId, Name = "Trip", Description = "d", Amount = 100, Status = Status.Active });
            foreach (var (amount, type) in new[] { (60m, TransactionType.Debit), (20m, TransactionType.Credit) })
            {
                db.Transactions.Add(new Transaction
                {
                    Id = Guid.NewGuid(), Date = DateTime.UtcNow, Description = $"HOTEL {type}", Amount = amount,
                    TransactionType = type, AccountId = Account.DefaultCreditCardId, Hash = Guid.NewGuid().ToString(), BudgetId = budgetId
                });
            }
        });

        var budget = await (await client.GetAsync($"/api/Budget/{budgetId}")).ReadAsync<BudgetOutputDto>();

        Assert.Equal((40m, 60m, 40m), (budget.TotalSpent, budget.TotalRemaining, budget.PercentageUsed));
    }

    // ---- Validation

    public static TheoryData<object> InvalidTransactions => new()
    {
        ManualTransaction(transactionType: null),
        ManualTransaction(flow: 99),
        ManualTransaction(date: null),
        ManualTransaction(amount: 0),
        ManualTransaction(amount: -5),
        new { date = "2026-09-10", description = "NETFLIX", amount = 16.99, categoryId = Guid.NewGuid(), transactionType = "Debit", accountId = Account.DefaultCreditCardId },
        new { date = "2026-09-10", description = "NETFLIX", amount = 16.99, categoryId = DefaultCategories.Dining, transactionType = "Debit" },
    };

    [Theory]
    [MemberData(nameof(InvalidTransactions))]
    public async Task CreateTransaction_MissingOrInvalidValues_Return400(object transaction)
    {
        await using var factory = new FinanceApiFactory();

        var response = await factory.CreateClient().PostAsJsonAsync("/api/Transaction", transaction);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await factory.QueryAsync(db => db.Transactions.CountAsync()));
    }

    /// <summary>Just before the first insert of a balance, another connection stores that day's balance.</summary>
    private sealed class StoreTheBalanceFirst : DbCommandInterceptor
    {
        public string? ConnectionString;
        public volatile bool Done;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await StoreFirstAsync(command);
            return result;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await StoreFirstAsync(command);
            return result;
        }

        private async Task StoreFirstAsync(DbCommand command)
        {
            if (Done || !command.CommandText.Contains("INSERT INTO finance.\"AccountBalances\"", StringComparison.Ordinal)) return;
            Done = true;
            await using var other = new NpgsqlConnection(ConnectionString);
            await other.OpenAsync();
            await using var insert = new NpgsqlCommand(
                "INSERT INTO finance.\"AccountBalances\" (\"Id\", \"AccountId\", \"Date\", \"Amount\") VALUES (@id, @account, '2026-01-05', 100)", other);
            insert.Parameters.AddWithValue("id", Guid.NewGuid());
            insert.Parameters.AddWithValue("account", Account.DefaultSavingsId);
            await insert.ExecuteNonQueryAsync();
        }
    }
}
