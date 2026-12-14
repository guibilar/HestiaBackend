using System.Globalization;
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
/// EQ Bank CSV exports (savings and its sub-accounts, from the account's Details page): a header line, then one row per
/// movement, newest first, with the transfer date, the description, one signed amount written with "$" ("-$400.00" is
/// money out) and the balance after the row. Columns are found by name, so their order doesn't matter.
/// <para>
/// The balance after the newest row becomes the account's balance on that day, but only when every row takes the one
/// before it to its own balance: an export whose balances don't chain (a row left out, a file edited by hand) still
/// imports its transactions, without a balance that might be wrong.
/// </para>
/// </summary>
public class EqBankCsvParser : IStatementParser
{
    private const string DateHeader = "transfer date";
    private const string DescriptionHeader = "description";
    private const string AmountHeader = "amount";
    private const string BalanceHeader = "balance";

    private const string NotEqBankMessage =
        "This file doesn't look like an EQ Bank export. Expected a header line with Transfer date, Description and Amount.";

    private sealed record Row(Transaction Transaction, decimal Amount, decimal? Balance);

    public StatementFormat Format => StatementFormat.EqBank;

    public ParsedStatement Parse(Stream statement)
    {
        using var reader = new StringReader(StatementText.Read(statement));
        using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            MissingFieldFound = null,
            BadDataFound = null,
            HeaderValidated = null,
            PrepareHeaderForMatch = args => args.Header.Trim().ToLowerInvariant()
        });

        if (!csv.Read() || !csv.ReadHeader() || !HasRequiredHeaders(csv.HeaderRecord))
        {
            throw new InvalidStatementException(NotEqBankMessage);
        }
        var hasBalance = csv.HeaderRecord!.Any(h => h.Trim().Equals(BalanceHeader, StringComparison.OrdinalIgnoreCase));

        var rows = new List<Row>();
        var datedRows = 0;
        while (csv.Read())
        {
            var description = csv.GetField(DescriptionHeader);
            if (string.IsNullOrWhiteSpace(description) || !StatementText.TryParseDay(csv.GetField(DateHeader), out var date))
            {
                continue;
            }
            datedRows++;

            // "$8,000.00" not in quotes splits into two fields: the row would import as $8, with "000.00" as its balance.
            // (A trailing comma, an empty field past the last column, is harmless.)
            if (Enumerable.Range(csv.HeaderRecord!.Length, Math.Max(0, csv.Parser.Count - csv.HeaderRecord.Length))
                .Any(i => !string.IsNullOrWhiteSpace(csv.Parser[i])))
            {
                throw new InvalidStatementException(
                    $"The row of {date:yyyy-MM-dd} (“{description.Trim()}”) has more columns than the header line: an amount " +
                    "with a comma not in quotes? Was the file edited by hand or in a spreadsheet? Download it again and import that.");
            }

            if (!StatementText.TryParseAmount(csv.GetField(AmountHeader), out var amount) || amount == 0)
            {
                continue;
            }
            decimal? balance = hasBalance && StatementText.TryParseAmount(csv.GetField(BalanceHeader), out var after) ? after : null;

            rows.Add(new Row(new Transaction
            {
                Date = date,
                Description = description.Trim(),
                Amount = Math.Abs(amount),
                TransactionType = amount < 0 ? TransactionType.Debit : TransactionType.Credit
            }, amount, balance));
        }

        // A header and no dated rows: another export with similar column names, or an empty period.
        if (datedRows == 0)
        {
            throw new InvalidStatementException("No transactions found in this file. Is it an EQ Bank CSV export?");
        }

        return new ParsedStatement(rows.Select(r => r.Transaction).ToList(), IsCreditCardExport: false, ClosingBalance(rows));
    }

    /// <summary>
    /// The balance after the newest row, when every row's balance is the previous one's plus its amount. EQ writes the
    /// newest row first; a file in the other order (sorted in a spreadsheet) is read from its end. The order is the one
    /// the balances chain in, not the dates': rows of a single day say nothing about it.
    /// </summary>
    private static StatementBalance? ClosingBalance(List<Row> rows)
    {
        if (rows.Count == 0 || rows.Any(r => r.Balance is null)) return null;

        List<Row> newestFirst = [.. Enumerable.Reverse(rows)];
        var oldestFirst = Chains(newestFirst) ? newestFirst : Chains(rows) ? rows : null;
        if (oldestFirst is null) return null;

        var newest = oldestFirst[^1];
        // Read oldest first, the dates can't run backwards: a file whose balances only happen to add up is not trusted.
        for (var i = 1; i < oldestFirst.Count; i++)
        {
            if (oldestFirst[i].Transaction.Date < oldestFirst[i - 1].Transaction.Date) return null;
        }
        return new StatementBalance(newest.Transaction.Date, newest.Balance!.Value);
    }

    /// <summary>Each row, read oldest first, takes the previous row's balance to its own.</summary>
    private static bool Chains(List<Row> oldestFirst)
    {
        for (var i = 1; i < oldestFirst.Count; i++)
        {
            if (oldestFirst[i - 1].Balance + oldestFirst[i].Amount != oldestFirst[i].Balance) return false;
        }
        return true;
    }

    // CsvHelper hands back the header line as written; columns are looked up by their lower-cased names.
    private static bool HasRequiredHeaders(string[]? headers)
    {
        var names = headers?.Select(header => header.Trim().ToLowerInvariant()).ToHashSet();
        return names is not null && new[] { DateHeader, DescriptionHeader, AmountHeader }.All(names.Contains);
    }
}
