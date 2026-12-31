using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Events;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Application.Services;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Hestia.Modules.Finance.Application.Investments;

/// <summary>
/// The money of the GICs in their cash accounts. For each GIC with a cash account, Finance adds a transaction for each
/// payment up to today: the purchase on the start date (a transfer out), each interest payment (income), and the
/// maturity (the principal as a transfer in, the last interest as income). A renewal moves money from GIC to GIC: only
/// the difference, when there is one, goes through the cash account.
/// <para>
/// A statement row in the cash account for the same amount, in the same direction, within <see cref="MatchDays"/> days
/// of a payment, is the same money. The GIC row takes its date, and the statement row is hidden: it keeps its hash, so
/// that the next import of the statement does not add it again. A person can restore it: then both stay.
/// </para>
/// Run it in a change (<see cref="FinanceChanges"/>): after a GIC changes, after an import, and once a day.
/// </summary>
public class GicCash(
    IGicRepository gics,
    ITransactionRepository transactions,
    TransactionRules rules,
    ReportingCalendar calendar,
    FinanceChanges changes,
    ILogger<GicCash> logger)
{
    /// <summary>How many days a statement row can be from the payment of a GIC.</summary>
    public const int MatchDays = 5;

    /// <summary>The start of the hash of the rows that Finance adds for a GIC.</summary>
    public const string HashPrefix = "gic:";

    /// <summary>
    /// Brings the rows of all GICs up to date with the GICs and today. <paramref name="without"/>: a GIC that is about
    /// to be deleted, whose rows go away (and whose statement rows come back).
    /// </summary>
    public async Task<GicCashResult> SyncAsync(Guid? without = null, CancellationToken cancellationToken = default)
    {
        // One sync at a time: the daily run and a change at the same time would add the same rows twice.
        await transactions.LockGicRowsAsync(cancellationToken);
        var today = calendar.Today();
        var all = await gics.GetAllAsync(cancellationToken);
        // A renewal that is about to be deleted renews nothing: the maturity of the GIC that it renewed comes back.
        var renewals = all.Where(g => g.RenewedFromId is not null && g.Id != without).ToDictionary(g => g.RenewedFromId!.Value);
        var byId = all.ToDictionary(g => g.Id);
        var planned = all
            .Where(g => g.Id != without)
            .SelectMany(g => g.CashAccountId is not null ? Planned(g, byId, renewals) : MoneyBack(g, byId))
            .Where(row => row.Date <= today)
            .ToList();

        var stored = await transactions.GetGicRowsAsync(cancellationToken);
        var own = stored.Where(t => t.Hash.StartsWith(HashPrefix, StringComparison.Ordinal))
            .GroupBy(t => t.Hash).ToDictionary(g => g.Key, g => g.First());
        // The statement rows that a payment matched (hidden, or restored by a person): the payment is matched.
        var statementRows = stored.Where(t => !t.Hash.StartsWith(HashPrefix, StringComparison.Ordinal)).ToList();
        var result = new GicCashResult();
        // A payment that is no longer planned, or that no longer fits its statement row (another account, amount, or a day
        // too far): the statement row comes back.
        var payments = planned
            .GroupBy(row => ((Guid?)row.GicId, (string?)row.Payment))
            .ToDictionary(g => g.Key, g => (g.First().AccountId, g.First().Date, Signed: g.Sum(row => row.Signed)));
        foreach (var row in statementRows.Where(t => t.GicId is not null))
        {
            if (!payments.TryGetValue((row.GicId, row.GicEvent), out var payment) || payment.AccountId != row.AccountId ||
                payment.Signed != Signed(row) || Math.Abs((row.Date - payment.Date).TotalDays) > MatchDays)
            {
                Unlink(row, result);
            }
        }
        var matched = statementRows.Where(t => t.GicId is not null).ToLookup(t => (t.GicId, t.GicEvent));

        var classifier = await rules.ClassifierAsync(cancellationToken);
        foreach (var row in planned)
        {
            if (own.Remove(row.Hash, out var existing))
            {
                Update(existing, row, matched[(row.GicId, row.Payment)].Any(), result);
                continue;
            }
            var added = new Transaction
            {
                Id = Guid.CreateVersion7(),
                Date = row.Date,
                Description = row.Description,
                Amount = row.Amount,
                TransactionType = row.Type,
                AccountId = row.AccountId,
                Hash = row.Hash,
                GicId = row.GicId,
                GicEvent = row.Event,
                Flow = row.Flow,
                FlowLocked = true,
            };
            classifier.Classify(added, row.AccountType);
            transactions.Stage(added);
            result.Added.Add(added);
        }

        // Rows that no payment plans any more (a new date, no cash account, a deleted GIC): removed, and the statement
        // rows that they matched come back.
        foreach (var gone in own.Values)
        {
            transactions.Unstage(gone);
            result.Removed.Add(gone);
        }
        await transactions.SaveChangesAsync(cancellationToken);

        await MatchAsync(planned, statementRows, result, cancellationToken);
        await transactions.SaveChangesAsync(cancellationToken);

        await changes.RaiseChangedAsync(result.Added, TransactionChange.Added, cancellationToken);
        await changes.RaiseChangedAsync(result.Updated.Except(result.Added).Distinct().ToList(), TransactionChange.Updated, cancellationToken);
        await changes.RaiseChangedAsync([.. result.Removed, .. result.Hidden], TransactionChange.Deleted, cancellationToken);
        await changes.RaiseChangedAsync(result.Restored, TransactionChange.Restored, cancellationToken);
        if (result.Changed)
        {
            logger.LogInformation("GIC cash: {Added} added, {Updated} updated, {Removed} removed, {Hidden} statement rows matched, {Restored} restored",
                result.Added.Count, result.Updated.Count, result.Removed.Count, result.Hidden.Count, result.Restored.Count);
        }
        return result;
    }

    /// <summary>
    /// Finds a statement row for each payment that has none: the same account, amount and direction, within
    /// <see cref="MatchDays"/> days, the closest first. The rows of the payment take its date.
    /// </summary>
    private async Task MatchAsync(List<PlannedRow> planned, List<Transaction> statementRows, GicCashResult result,
        CancellationToken cancellationToken)
    {
        var done = statementRows.Where(t => t.GicId is not null).Select(t => (t.GicId, t.GicEvent)).ToHashSet();
        var open = planned
            .GroupBy(row => (row.GicId, row.Payment))
            .Where(payment => !done.Contains((payment.Key.GicId, payment.Key.Payment)))
            .Select(payment => new Payment(payment.Key.GicId, payment.Key.Payment, payment.First().AccountId, payment.First().Date,
                payment.Sum(row => row.Signed), payment.Select(row => row.Hash).ToList()))
            .Where(payment => payment.Signed != 0m)
            .ToList();
        if (open.Count == 0)
        {
            return;
        }
        var candidates = await transactions.GetGicMatchCandidatesAsync(
            open.Select(p => p.AccountId).Distinct().ToList(),
            open.Select(p => Math.Abs(p.Signed)).Distinct().ToList(),
            open.Min(p => p.Date).AddDays(-MatchDays), open.Max(p => p.Date).AddDays(MatchDays), cancellationToken);
        var rows = (await transactions.GetGicRowsAsync(cancellationToken))
            .Where(t => t.Hash.StartsWith(HashPrefix, StringComparison.Ordinal))
            .GroupBy(t => t.Hash).ToDictionary(g => g.Key, g => g.First());
        var taken = new HashSet<Guid>();
        foreach (var payment in open.OrderBy(p => p.Date))
        {
            // A person deleted the rows of the payment: the statement row stays as it is.
            if (payment.Hashes.All(hash => !rows.TryGetValue(hash, out var row) || row.Hidden))
            {
                continue;
            }
            var match = candidates
                .Where(t => !taken.Contains(t.Id) && t.AccountId == payment.AccountId && Signed(t) == payment.Signed &&
                            Math.Abs((t.Date - payment.Date).TotalDays) <= MatchDays)
                .OrderBy(t => Math.Abs((t.Date - payment.Date).TotalDays)).ThenBy(t => t.Date).ThenBy(t => t.Id)
                .FirstOrDefault();
            if (match is null)
            {
                continue;
            }
            taken.Add(match.Id);
            match.Hidden = true;
            match.GicId = payment.GicId;
            match.GicEvent = payment.Key;
            result.Hidden.Add(match);
            foreach (var hash in payment.Hashes)
            {
                if (rows.TryGetValue(hash, out var row) && row.Date != match.Date)
                {
                    row.Date = match.Date;
                    result.Updated.Add(row);
                }
            }
        }
    }

    private static void Update(Transaction existing, PlannedRow row, bool matched, GicCashResult result)
    {
        var changed = false;
        if (existing.AccountId != row.AccountId)
        {
            existing.AccountId = row.AccountId;
            existing.Account = null;
            existing.Date = row.Date;
            changed = true;
        }
        if (existing.Amount != row.Amount || existing.TransactionType != row.Type)
        {
            existing.Amount = row.Amount;
            existing.TransactionType = row.Type;
            changed = true;
        }
        // A description that a person wrote stays; a generated one follows the issuer.
        if (existing.Description != row.Description && IsGenerated(existing.Description))
        {
            existing.Description = row.Description;
            changed = true;
        }
        // A matched payment keeps the date of its statement row.
        if (!matched && existing.Date != row.Date)
        {
            existing.Date = row.Date;
            changed = true;
        }
        if (changed && !existing.Hidden)
        {
            result.Updated.Add(existing);
        }
    }

    private static readonly string[] Labels =
        ["GIC purchase", "GIC interest", "GIC maturity", "GIC cashed early", "GIC renewal top-up", "GIC renewal cash out"];

    private static bool IsGenerated(string description) =>
        Labels.Any(label => description.StartsWith(label + " · ", StringComparison.Ordinal));

    private static void Unlink(Transaction row, GicCashResult result)
    {
        var wasHidden = row.Hidden;
        row.GicId = null;
        row.GicEvent = null;
        row.Hidden = false;
        if (wasHidden)
        {
            result.Restored.Add(row);
        }
    }

    private static decimal Signed(Transaction t) => t.TransactionType == TransactionType.Credit ? t.Amount : -t.Amount;

    /// <summary>
    /// The rows of a GIC without a cash account: none, unless it renews a GIC that has one and takes less than the maturity
    /// value. The rest then goes back to the cash account of the renewed GIC.
    /// </summary>
    private static IEnumerable<PlannedRow> MoneyBack(Gic gic, Dictionary<Guid, Gic> byId)
    {
        if (gic.RenewedFromId is not { } renewedId || !byId.TryGetValue(renewedId, out var renewed) ||
            renewed.CashAccountId is not { } accountId)
        {
            yield break;
        }
        var rest = MaturityValue(renewed) - gic.Principal;
        if (rest > 0m)
        {
            yield return new PlannedRow(gic.Id, "renewal", "renewal", accountId, renewed.CashAccount?.Type ?? AccountType.Chequing,
                gic.StartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), rest, Flow.Transfer, $"GIC renewal cash out · {gic.Issuer}");
        }
    }

    private static decimal MaturityValue(Gic gic)
    {
        var terms = GicTerms.Of(gic);
        return GicCalculator.Calculate(terms, terms.MaturityDate).MaturityValue;
    }

    /// <summary>The rows of one GIC, on every day, in its cash account.</summary>
    private static IEnumerable<PlannedRow> Planned(Gic gic, Dictionary<Guid, Gic> byId, Dictionary<Guid, Gic> renewals)
    {
        var accountId = gic.CashAccountId!.Value;
        var accountType = gic.CashAccount?.Type ?? AccountType.Chequing;
        var terms = GicTerms.Of(gic);
        var start = gic.StartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        PlannedRow Row(string @event, string payment, DateTime date, decimal signed, Flow flow, string description) =>
            new(gic.Id, @event, payment, accountId, accountType, date, signed, flow, $"{description} · {gic.Issuer}");

        if (gic.RenewedFromId is { } renewedId && byId.TryGetValue(renewedId, out var renewed))
        {
            // The money of the renewed GIC pays for this one: only the difference goes through the cash account.
            var difference = gic.Principal - MaturityValue(renewed);
            if (difference > 0m)
            {
                yield return Row("renewal", "renewal", start, -difference, Flow.Transfer, "GIC renewal top-up");
            }
            else if (difference < 0m)
            {
                yield return Row("renewal", "renewal", start, -difference, Flow.Transfer, "GIC renewal cash out");
            }
        }
        else
        {
            yield return Row("purchase", "purchase", start, -gic.Principal, Flow.Transfer, "GIC purchase");
        }

        var renewedAtMaturity = renewals.ContainsKey(gic.Id);
        foreach (var payment in GicCalculator.Payments(terms))
        {
            var date = payment.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            if (!payment.AtMaturity)
            {
                var key = $"interest-{payment.Date:yyyyMMdd}";
                yield return Row(key, key, date, payment.Amount, Flow.Income, "GIC interest");
                continue;
            }
            if (renewedAtMaturity)
            {
                // The money stays in GICs: the renewal has the difference.
                continue;
            }
            yield return Row("maturity", "maturity", date, gic.Principal, Flow.Transfer,
                gic.CashedOn is null ? "GIC maturity" : "GIC cashed early");
            var interest = payment.Amount - gic.Principal;
            if (interest > 0m)
            {
                yield return Row("maturity-interest", "maturity", date, interest, Flow.Income, "GIC interest");
            }
        }
    }

    /// <param name="Event">Which row: "purchase", "interest-yyyyMMdd", "maturity", "maturity-interest", "renewal".</param>
    /// <param name="Payment">Which payment: the maturity has two rows (principal and interest) and one statement row.</param>
    /// <param name="Signed">Money in is positive.</param>
    private sealed record PlannedRow(Guid GicId, string Event, string Payment, Guid AccountId, AccountType AccountType,
        DateTime Date, decimal Signed, Flow Flow, string Description)
    {
        public string Hash => $"{HashPrefix}{GicId:N}:{Event}";
        public decimal Amount => Math.Abs(Signed);
        public TransactionType Type => Signed >= 0m ? TransactionType.Credit : TransactionType.Debit;
    }

    private sealed record Payment(Guid GicId, string Key, Guid AccountId, DateTime Date, decimal Signed, List<string> Hashes);
}

/// <summary>What a sync changed.</summary>
public sealed class GicCashResult
{
    public List<Transaction> Added { get; } = [];
    public List<Transaction> Updated { get; } = [];
    public List<Transaction> Removed { get; } = [];

    /// <summary>Statement rows that a payment matched.</summary>
    public List<Transaction> Hidden { get; } = [];

    /// <summary>Statement rows that came back.</summary>
    public List<Transaction> Restored { get; } = [];

    public bool Changed => Added.Count + Updated.Count + Removed.Count + Hidden.Count + Restored.Count > 0;
}
