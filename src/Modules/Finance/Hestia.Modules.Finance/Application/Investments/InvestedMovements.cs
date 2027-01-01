using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Investments;

/// <summary>
/// The transactions that move money into (positive) or out of (negative) investments:
/// <list type="bullet">
/// <item>a transfer on an investment account. Buying, selling, and dividends stay inside the account, so they do not count;</item>
/// <item>the principal of a GIC that leaves or comes back to its cash account (<see cref="GicCash"/>). The money leaves the
/// chequing or savings account, and the GIC is the investment.</item>
/// </list>
/// </summary>
public static class InvestedMovements
{
    /// <summary>The signed amount of each transaction that counts, by its id.</summary>
    public static Dictionary<Guid, decimal> Of(IReadOnlyCollection<Transaction> transactions, IEnumerable<Gic> gics)
    {
        var transfers = transactions
            .Where(t => t is { Flow: Flow.Transfer, TransactionType: not null })
            .ToList();
        var onAccounts = transfers.Where(t => t.Account!.Type == AccountType.Investment).ToList();
        var moved = onAccounts.ToDictionary(t => t.Id, Signed);

        // The statement of the account that holds the GIC can show the same money: then that row counts, not the GIC row.
        var holders = gics.ToDictionary(g => g.Id, g => g.AccountId);
        var taken = new HashSet<Guid>();
        foreach (var row in transfers.Where(t => t.GicId is not null && t.Account!.Type != AccountType.Investment).OrderBy(t => t.Date))
        {
            var same = onAccounts
                .Where(t => holders.TryGetValue(row.GicId!.Value, out var holder) && t.AccountId == holder && !taken.Contains(t.Id) &&
                            Signed(t) == -Signed(row) && Gap(t, row) <= GicCash.MatchDays)
                .OrderBy(t => Gap(t, row)).ThenBy(t => t.Id)
                .FirstOrDefault();
            if (same is not null)
            {
                taken.Add(same.Id);
                continue;
            }
            moved[row.Id] = -Signed(row);
        }
        return moved;
    }

    private static decimal Signed(Transaction t) => t.TransactionType == TransactionType.Credit ? t.Amount : -t.Amount;

    private static double Gap(Transaction a, Transaction b) => Math.Abs((a.Date - b.Date).TotalDays);
}
