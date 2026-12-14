using System.Globalization;
using System.Text.RegularExpressions;
using CsvHelper;
using CsvHelper.Configuration;
using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Import;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Domain.Exceptions;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Infrastructure.Import;

/// <summary>
/// CIBC CSV exports: no header; columns are date (yyyy-MM-dd), description, money out, money in, and on credit card
/// exports the masked card number. Read as UTF-8, or as Windows-1252 when the file is not valid UTF-8 (as saved by
/// Excel on Windows).
/// </summary>
public partial class CibcCsvParser : IStatementParser
{
    private const int DateColumn = 0;
    private const int DescriptionColumn = 1;
    private const int MoneyOutColumn = 2;
    private const int MoneyInColumn = 3;
    private const int CardNumberColumn = 4;

    public StatementFormat Format => StatementFormat.Cibc;

    public ParsedStatement Parse(Stream statement)
    {
        var transactions = new List<Transaction>();
        var datedRows = 0;
        var cardRows = 0;
        using var reader = new StringReader(StatementText.Read(statement));
        // Short rows read as missing fields (null) and stray quotes as data, so any file gets row-by-row checks
        // below instead of an exception halfway through.
        using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = false,
            MissingFieldFound = null,
            BadDataFound = null
        });

        while (csv.Read())
        {
            // Read with this format, a Neo file would come out as no transactions at all, which looks like success.
            if (string.Equals(csv.GetField(DateColumn)?.Trim(), "Transaction Date", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidStatementException(
                    "This file has a header line, as Neo Financial exports do, but this account reads CIBC files. " +
                    "Set the account's statement format to Neo, or choose another account.");
            }
            // An EQ Bank file would read its signed amount as money out and its balance as money in.
            if (string.Equals(csv.GetField(DateColumn)?.Trim(), "Transfer date", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidStatementException(
                    "This file has a header line, as EQ Bank exports do, but this account reads CIBC files. " +
                    "Set the account's statement format to EqBank, or choose another account.");
            }
            var description = csv.GetField(DescriptionColumn);
            if (string.IsNullOrEmpty(description) || !StatementText.TryParseDay(csv.GetField(DateColumn), out var date))
            {
                continue;
            }
            datedRows++;

            // "1,234.50" not in quotes splits into "1" and "234.50": as money out and money in, or as money in and a
            // last column of "234.50". A CIBC row has one of the two amounts, then the card number, a note or nothing.
            var card = csv.GetField(CardNumberColumn)?.Trim() ?? "";
            if (SplitAmountRest().IsMatch(card)) StatementText.RefuseExtraFields(csv, CardNumberColumn, date, description);
            if (MaskedCardNumber().IsMatch(card)) cardRows++;

            var moneyOut = Amount(csv.GetField(MoneyOutColumn), date, description);
            var moneyIn = Amount(csv.GetField(MoneyInColumn), date, description);
            if (moneyOut != 0 && moneyIn != 0)
            {
                StatementText.RefuseExtraFields(csv, MoneyInColumn, date, description);
            }

            // Every movement is kept; the flow rules decide later what counts as spending, income or neither.
            Add(transactions, moneyOut, date, description, TransactionType.Debit);
            Add(transactions, moneyIn, date, description, TransactionType.Credit);
        }

        // Not a single dated row: another bank's export, a spreadsheet, or not a CSV at all. Saying "0 imported"
        // would look like success.
        if (datedRows == 0)
        {
            throw new InvalidStatementException(
                "No transactions found in this file. Is it a CIBC CSV export (date, description, money out, money in)?");
        }

        return new ParsedStatement(transactions, IsCreditCardExport: cardRows > 0);
    }

    /// <summary>
    /// A column's amount, 0 when blank. CIBC writes both columns positive: the column says the direction. A negative one
    /// is refused rather than stored as a negative amount, which would count backwards in every total.
    /// </summary>
    private static decimal Amount(string? field, DateTime date, string description)
    {
        if (!StatementText.TryParseAmount(field, out var amount)) return 0;
        if (amount < 0)
        {
            throw new InvalidStatementException(
                $"The row of {date:yyyy-MM-dd} (“{description.Trim()}”) has a negative amount, {field!.Trim()}: CIBC writes " +
                "money out and money in in their own columns, both positive. Was the file edited by hand or in a spreadsheet? " +
                "Download it again and import that.");
        }
        return amount;
    }

    private static void Add(List<Transaction> transactions, decimal amount, DateTime date, string description, TransactionType type)
    {
        if (amount == 0)
        {
            return;
        }

        transactions.Add(new Transaction
        {
            Date = date,
            Description = description,
            Amount = amount,
            TransactionType = type
        });
    }

    // "234.50": what is left of "1,234.50" after the comma.
    [GeneratedRegex(@"^\d{3}(\.\d{1,2})?$")]
    private static partial Regex SplitAmountRest();

    // "4500********1234", as in the last column of a CIBC card export.
    [GeneratedRegex(@"^\d{4}\*+\d{3,4}$")]
    private static partial Regex MaskedCardNumber();
}
