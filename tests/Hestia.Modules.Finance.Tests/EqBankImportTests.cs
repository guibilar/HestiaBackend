using System.Net;
using System.Net.Http.Json;
using System.Text;
using Hestia.Modules.Finance.Application.Import;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Domain.Exceptions;
using Hestia.Modules.Finance.Infrastructure.Import;
using Hestia.Platform.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Finance.Tests;

/// <summary>EQ Bank CSV exports: signed amounts with "$", newest first, and the balance after each row.</summary>
public class EqBankImportTests
{
    // As EQ writes it: newest first, the description cut at 26 characters, each balance the one below plus the amount.
    private const string EqSavings = """
        Transfer date,Description,Amount,Balance
        2026-12-09,Transfer from CIBC Chequin,$8000.00,$8100.00
        2026-12-08,Transfer from 100000001 to 100000002,-$400.00,$100.00
        2026-12-08,Interac e-Transfer received from Someone,$500.00,$500.00
        """;

    private static ParsedStatement Parse(string csv) =>
        new EqBankCsvParser().Parse(new MemoryStream(Encoding.UTF8.GetBytes(csv)));

    private static async Task<Guid> AddAccountAsync(HttpClient client, string name = "EQ savings")
    {
        var response = await client.PostAsJsonAsync("/api/Accounts",
            new { name, type = AccountType.Savings, format = StatementFormat.EqBank }, FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadAsync<AccountOutputDto>()).Id;
    }

    // ---- Parser

    [Fact]
    public void Parser_ReadsSignedDollarAmounts_AndTheNewestBalance()
    {
        var parsed = Parse(EqSavings);

        Assert.Equal(
        [
            (new DateTime(2026, 12, 9), "Transfer from CIBC Chequin", 8000m, TransactionType.Credit),
            (new DateTime(2026, 12, 8), "Transfer from 100000001 to 100000002", 400m, TransactionType.Debit),
            (new DateTime(2026, 12, 8), "Interac e-Transfer received from Someone", 500m, TransactionType.Credit)
        ], parsed.Transactions.Select(t => (t.Date, t.Description, t.Amount, t.TransactionType!.Value)));
        Assert.False(parsed.IsCreditCardExport);
        Assert.Equal(new StatementBalance(new DateTime(2026, 12, 9), 8100m), parsed.ClosingBalance);
    }

    [Fact]
    public void Parser_FindsColumnsByName_ReadsThousandsAndOldestFirstFiles()
    {
        var parsed = Parse("""
            "Description","Balance","Amount","Transfer date"
            "Interest received","$1,000.25","$0.25","2026-11-30"
            "Bill payment","$765.25","-$235.00","2026-12-01"
            """);

        Assert.Equal([(0.25m, TransactionType.Credit), (235m, TransactionType.Debit)],
            parsed.Transactions.Select(t => (t.Amount, t.TransactionType!.Value)));
        Assert.Equal(new StatementBalance(new DateTime(2026, 12, 1), 765.25m), parsed.ClosingBalance);
    }

    [Fact]
    public void Parser_FindsTheOrderFromTheBalances_WhenEveryRowIsOnOneDay()
    {
        // Oldest first, all on one day: the dates can't tell which row is the newest, the balances can.
        var parsed = Parse("""
            Transfer date,Description,Amount,Balance
            2026-12-08,Interac e-Transfer received,$500.00,$500.00
            2026-12-08,Transfer out,-$400.00,$100.00
            """);

        Assert.Equal(new StatementBalance(new DateTime(2026, 12, 8), 100m), parsed.ClosingBalance);
    }

    [Theory]
    [InlineData("""
        Transfer date,Description,Amount,Balance
        2026-12-09,Transfer in,$8000.00,$8100.00
        2026-12-08,Transfer out,-$400.00,$50.00
        """)]                                                       // balances that don't chain: a row left out
    [InlineData("""
        Transfer date,Description,Amount,Balance
        2026-12-08,Transfer in,$8000.00,$8100.00
        2026-12-09,Transfer out,-$400.00,$100.00
        """)]                                                       // they chain only with the dates running backwards
    [InlineData("Transfer date,Description,Amount\n2026-12-09,Transfer in,$8000.00")] // no balance column
    public void Parser_BalancesThatDontAddUp_StillImportTheRows_WithoutABalance(string csv)
    {
        var parsed = Parse(csv);

        Assert.NotEmpty(parsed.Transactions);
        Assert.Null(parsed.ClosingBalance);
    }

    [Theory]
    [InlineData("2026-01-03,METRO,8.00,")]                                         // a CIBC file: no header
    [InlineData("Transaction Date,Posted Date,Status,Description,Amount\n2026-08-31,2026-09-01,Posted,METRO,-8.00")] // Neo
    [InlineData("")]
    public void Parser_FileWithoutEqHeaders_IsRejected(string content)
    {
        var ex = Assert.Throws<InvalidStatementException>(() => Parse(content));

        Assert.Contains("EQ Bank", ex.Message);
    }

    [Fact]
    public void Parser_HeaderWithoutRows_IsRejected()
    {
        Assert.Throws<InvalidStatementException>(() => Parse("Transfer date,Description,Amount,Balance"));
    }

    [Fact]
    public void Parser_RefusesAmountsASpreadsheetRewrote()
    {
        var ex = Assert.Throws<InvalidStatementException>(() => Parse("""
            Transfer date,Description,Amount,Balance
            2026-12-08,Bill payment,($400.00),$100.00
            """));

        Assert.Contains("($400.00)", ex.Message);
    }

    [Fact]
    public void Parser_RefusesAThousandsCommaOutsideQuotes_RatherThanImportingEightDollars()
    {
        var ex = Assert.Throws<InvalidStatementException>(() => Parse("""
            Transfer date,Description,Amount,Balance
            2026-12-09,Transfer in,$8,000.00,$8,100.00
            """));

        Assert.Contains("more columns than the file should", ex.Message);
        // An empty field after the last column is only a trailing comma.
        Assert.Single(Parse("Transfer date,Description,Amount,Balance\n2026-12-09,Transfer in,$8000.00,$8100.00,\n").Transactions);
    }

    [Fact]
    public void CibcParser_RejectsAnEqFile_InsteadOfReadingItsBalanceAsMoneyIn()
    {
        var ex = Assert.Throws<InvalidStatementException>(() =>
            new CibcCsvParser().Parse(new MemoryStream(Encoding.UTF8.GetBytes(EqSavings))));

        Assert.Contains("EQ Bank", ex.Message);
    }

    // ---- Import

    [Fact]
    public async Task Import_IntoAnEqAccount_AddsItsRows_RecordsTheBalance_AndAgainAddsNothing()
    {
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();
        var accountId = await AddAccountAsync(client);

        var first = await (await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(EqSavings, accountId.ToString())))
            .ReadAsync<ImportResultDto>();
        var again = await (await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(EqSavings, accountId.ToString())))
            .ReadAsync<ImportResultDto>();

        Assert.Equal((3, 3, 0), (first.Read, first.Added, first.Skipped));
        Assert.Equal((3, 0, 3), (again.Read, again.Added, again.Skipped));
        Assert.Equal((8100m, new DateTime(2026, 12, 9)), (first.Balance, first.BalanceDate));
        var balance = await factory.QueryAsync(db => db.AccountBalances.SingleAsync());
        Assert.Equal((accountId, new DateTime(2026, 12, 9), 8100m), (balance.AccountId, balance.Date, balance.Amount));
    }

    [Fact]
    public async Task Import_ASubAccountFedByTheMainOne_IsntTakenForTheMainAccountsFile()
    {
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();
        var mainId = await AddAccountAsync(client);
        var goalId = await AddAccountAsync(client, "EQ trip goal");
        // EQ words a transfer between its accounts the same on both sides: same day, amount and description, so the
        // same hash. Only the direction tells the main account's row from the goal account's.
        const string main = """
            Transfer date,Description,Amount,Balance
            2026-12-03,Transfer from 100000001 to 100000002,-$50.00,$850.00
            2026-12-02,Transfer from 100000001 to 100000002,-$50.00,$900.00
            2026-12-01,Transfer from 100000001 to 100000002,-$50.00,$950.00
            """;
        const string goal = """
            Transfer date,Description,Amount,Balance
            2026-12-03,Transfer from 100000001 to 100000002,$50.00,$150.00
            2026-12-02,Transfer from 100000001 to 100000002,$50.00,$100.00
            2026-12-01,Transfer from 100000001 to 100000002,$50.00,$50.00
            """;
        await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(main, mainId.ToString()));

        var response = await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(goal, goalId.ToString()));
        var wrongAccount = await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(main, goalId.ToString()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((3, 3), ((await response.ReadAsync<ImportResultDto>()).Read, (await factory.QueryAsync(db =>
            db.Transactions.CountAsync(t => t.AccountId == goalId)))));
        // The main account's own file, picked into the goal account by mistake, is still caught.
        Assert.Equal(HttpStatusCode.Conflict, wrongAccount.StatusCode);
    }

    [Fact]
    public async Task Import_AnEqFileIntoACibcAccount_ExplainsTheMismatch()
    {
        await using var factory = new FinanceApiFactory();
        var client = factory.CreateClient();

        var response = await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(EqSavings, "Savings"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadAsync<HttpValidationProblemDetails>();
        Assert.Contains("EqBank", Assert.Single(problem.Errors["file"]));
        Assert.Equal(0, await factory.QueryAsync(db => db.Transactions.CountAsync()));
    }
}
