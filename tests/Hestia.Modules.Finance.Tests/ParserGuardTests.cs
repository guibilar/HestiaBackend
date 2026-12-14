using System.Text;
using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Exceptions;
using Hestia.Modules.Finance.Infrastructure.Import;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Tests;

/// <summary>
/// What every CSV reader refuses rather than imports wrong: an amount split by a comma left out of quotes, commas that
/// aren't thousands, and (CIBC) a negative amount.
/// </summary>
public class ParserGuardTests
{
    private static ParsedStatementRows Parse(IStatementParser parser, string csv) =>
        new(parser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(csv))).Transactions
            .Select(t => (t.Description, t.Amount, t.TransactionType!.Value)).ToList());

    private sealed record ParsedStatementRows(List<(string Description, decimal Amount, TransactionType Type)> Rows);

    [Theory]
    [InlineData("2026-01-03,METRO,1,234.50,\n")]                       // money out split: $1 out and $234.50 in
    [InlineData("2026-01-03,PAYMENT,,1,234.50\n")]                     // money in split: $1 in and "234.50" as the card
    [InlineData("2026-01-03,METRO,1,234.50,,4500********1234\n")]      // on a card export
    public void Cibc_RefusesASplitAmount_RatherThanImportingADollar(string csv)
    {
        var ex = Assert.Throws<InvalidStatementException>(() => Parse(new CibcCsvParser(), csv));

        Assert.Contains("more columns than the file should", ex.Message);
    }

    [Theory]
    [InlineData("2026-01-03,METRO,-12.00,\n")]
    [InlineData("2026-01-03,REFUND,,-12.00\n")]
    public void Cibc_RefusesANegativeAmount_RatherThanStoringIt(string csv)
    {
        var ex = Assert.Throws<InvalidStatementException>(() => Parse(new CibcCsvParser(), csv));

        Assert.Contains("negative amount, -12.00", ex.Message);
    }

    [Fact]
    public void Cibc_StillReadsQuotedCommasAndTrailingCommas()
    {
        var parsed = Parse(new CibcCsvParser(), """
            2026-12-10,"AMAZON* 2J81J57G3 VANCOUVER, BC",121.79,,4500********6401
            2026-12-09,PAYMENT THANK YOU,,"1,060.61",4500********6401
            2026-12-08,METRO,8.00,,
            """);

        Assert.Equal(
        [
            ("AMAZON* 2J81J57G3 VANCOUVER, BC", 121.79m, TransactionType.Debit),
            ("PAYMENT THANK YOU", 1060.61m, TransactionType.Credit),
            ("METRO", 8.00m, TransactionType.Debit)
        ], parsed.Rows);
    }

    [Fact]
    public void Neo_RefusesASplitAmount_RatherThanImportingADollar()
    {
        var ex = Assert.Throws<InvalidStatementException>(() => Parse(new NeoCsvParser(), """
            Transaction Date,Posted Date,Status,Description,Amount
            2026-08-31,2026-09-01,Posted,RENT,-1,234.50
            """));

        Assert.Contains("more columns than the file should", ex.Message);
    }

    [Theory]
    [InlineData("\"1,2.00\"")]     // commas that aren't thousands: 12 to decimal.Parse
    [InlineData("\"12,34.00\"")]
    [InlineData("12.00-")]         // a sign after the number
    [InlineData("12.345")]         // three decimals
    public void AllCsvReaders_RefuseAmountsNoBankWrites(string amount)
    {
        Assert.Throws<InvalidStatementException>(() => Parse(new CibcCsvParser(), $"2026-01-03,METRO,{amount},\n"));
        Assert.Throws<InvalidStatementException>(() => Parse(new NeoCsvParser(),
            $"Transaction Date,Description,Amount\n2026-01-03,METRO,{amount}\n"));
        Assert.Throws<InvalidStatementException>(() => Parse(new EqBankCsvParser(),
            $"Transfer date,Description,Amount\n2026-01-03,METRO,{amount}\n"));
    }

    [Theory]
    [InlineData("1769", 1769)]          // a whole amount, as a spreadsheet leaves it
    [InlineData("1769.5", 1769.5)]
    [InlineData("\"1,234,567.89\"", 1234567.89)]
    [InlineData("$12.00", 12)]
    public void AllCsvReaders_ReadAmountsAsBanksAndSpreadsheetsWriteThem(string amount, double expected)
    {
        var row = Assert.Single(Parse(new CibcCsvParser(), $"2026-01-03,METRO,{amount},\n").Rows);

        Assert.Equal((decimal)expected, row.Amount);
    }
}
