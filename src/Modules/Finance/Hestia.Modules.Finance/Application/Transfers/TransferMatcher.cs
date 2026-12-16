using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Transfers;

/// <param name="Transaction">The transfer with no other side.</param>
/// <param name="Recent">Within the window before today: the other side can still arrive.</param>
/// <param name="PossibleMatch">A row that could be the other side but isn't counted as a transfer; null when none is.</param>
public sealed record UnmatchedTransferRow(Transaction Transaction, bool Recent, Transaction? PossibleMatch);

/// <param name="Transfers">Newest first; the checked ones only when asked for.</param>
/// <param name="CheckedCount">The unmatched transfers that the person marked as checked.</param>
public sealed record UnmatchedTransfers(int WindowDays, IReadOnlyList<UnmatchedTransferRow> Transfers, int CheckedCount);

/// <summary>
/// Pairs the two sides of each transfer between the person's accounts: the same amount, money out on one account and
/// money in on another, at most <see cref="WindowDays"/> days apart. The two rows are not linked anywhere, and the net
/// worth needs no link: each account's balance moves on its own. A side left without a partner points at a statement
/// not imported yet, a row that is no transfer, or an account that Hestia doesn't track.
/// </summary>
public static class TransferMatcher
{
    /// <summary>How many days apart the two sides can post: a transfer between banks can take a few business days.</summary>
    public const int WindowDays = 5;

    /// <param name="transactions">The visible transactions of all accounts.</param>
    /// <param name="today">The reporting calendar's today.</param>
    public static List<UnmatchedTransferRow> FindUnmatched(IEnumerable<Transaction> transactions, DateTime today)
    {
        // The GIC rows that Finance adds move money into or out of a GIC, which is no account with rows of its own.
        var rows = transactions.Where(t => t.TransactionType is not null && t.GicId is null).ToList();
        var transfers = rows.Where(t => t.Flow == Flow.Transfer).ToList();

        var matched = new HashSet<Guid>();
        foreach (var sameAmount in transfers.GroupBy(t => t.Amount))
        {
            var outs = sameAmount.Where(t => t.TransactionType == TransactionType.Debit).ToList();
            var ins = sameAmount.Where(t => t.TransactionType == TransactionType.Credit).ToList();
            // The closest pairs first, so that two transfers of the same amount a week apart each find their own side.
            var pairs = outs
                .SelectMany(o => ins.Where(i => i.AccountId != o.AccountId && Gap(o, i) <= WindowDays), (o, i) => (Out: o, In: i))
                .OrderBy(p => Gap(p.Out, p.In))
                .ThenBy(p => p.Out.Date).ThenBy(p => p.Out.Id)
                .ThenBy(p => p.In.Date).ThenBy(p => p.In.Id);
            foreach (var (o, i) in pairs)
            {
                if (matched.Contains(o.Id) || matched.Contains(i.Id)) continue;
                matched.Add(o.Id);
                matched.Add(i.Id);
            }
        }

        var others = rows.Where(t => t.Flow is not (Flow.Transfer or Flow.Ignored)).ToLookup(t => t.Amount);
        var recentFrom = today.Date.AddDays(-WindowDays);
        return transfers
            .Where(t => !matched.Contains(t.Id))
            .OrderByDescending(t => t.Date).ThenBy(t => t.Id)
            .Select(t => new UnmatchedTransferRow(
                t,
                t.Date > recentFrom,
                others[t.Amount]
                    .Where(o => o.AccountId != t.AccountId && o.TransactionType != t.TransactionType && Gap(o, t) <= WindowDays)
                    .OrderBy(o => Gap(o, t)).ThenBy(o => o.Date).ThenBy(o => o.Id)
                    .FirstOrDefault()))
            .ToList();
    }

    private static int Gap(Transaction a, Transaction b) => Math.Abs((a.Date.Date - b.Date.Date).Days);
}
