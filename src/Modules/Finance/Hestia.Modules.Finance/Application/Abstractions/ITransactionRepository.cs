using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Abstractions;

public interface ITransactionRepository : IBaseRepository<Transaction>
{
    Task<PaginatedList<Transaction>> FilterAsync(TransactionFilterDto filter, CancellationToken cancellationToken = default);
    Task<List<Transaction>> FilterNoPaginationAsync(TransactionFilterDto filter, CancellationToken cancellationToken = default);

    /// <summary>The ones of these that exist and aren't deleted, tracked to be changed.</summary>
    Task<List<Transaction>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
    /// <summary>Tracked: every transaction whose category the rules decide (not hand-picked, not on a savings account).</summary>
    Task<List<Transaction>> GetRuleCategorizedAsync(CancellationToken cancellationToken = default);

    /// <summary>Tracked, with their account: every transaction whose category or flow the rules decide, deleted ones included.</summary>
    Task<List<Transaction>> GetRuleManagedAsync(CancellationToken cancellationToken = default);

    /// <summary>Tracked, hidden or not.</summary>
    Task<Transaction?> GetIncludingHiddenAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hides the rows generated as <see cref="Import.LegacyMonthlyRent"/> in these months (their first day) and returns
    /// the ones it hid.
    /// </summary>
    Task<List<Transaction>> HideLegacyMonthlyRentAsync(IReadOnlyCollection<DateTime> months, CancellationToken cancellationToken = default);

    /// <summary>The stored transaction with this hash on the account, hidden or not; null when there is none.</summary>
    Task<Transaction?> FindByHashAsync(Guid accountId, string hash, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many of these rows each account already has stored (hidden ones included), by hash and direction: the other
    /// side of a transfer between two accounts of one bank can have the same day, amount and description, and so the
    /// same hash, but moves the money the other way. Accounts with none are left out.
    /// </summary>
    Task<Dictionary<Guid, int>> CountHashesByAccountAsync(IReadOnlyCollection<string> debitHashes,
        IReadOnlyCollection<string> creditHashes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores the transactions whose hash is not yet stored for the account, all or nothing, and returns the ones
    /// that were added. Concurrent calls for the same account run one after the other. Inside a transaction that is
    /// open already (see <see cref="IUnitOfWork"/>), it uses that transaction.
    /// </summary>
    Task<IReadOnlyList<Transaction>> AddMissingAsync(Guid accountId, IReadOnlyCollection<Transaction> transactions, CancellationToken cancellationToken = default);

    /// <summary>Waits for the other syncs of the GIC rows to commit (<c>GicCash</c>). Call it in a transaction.</summary>
    Task LockGicRowsAsync(CancellationToken cancellationToken = default);

    /// <summary>The rows about a GIC, hidden ones included, tracked: the rows that Finance added, and the statement rows that they matched.</summary>
    Task<List<Transaction>> GetGicRowsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The visible rows of the accounts, from a day to a day (both included), with one of the amounts, that are not about
    /// a GIC: the statement rows that can be the payment of a GIC. Tracked.
    /// </summary>
    Task<List<Transaction>> GetGicMatchCandidatesAsync(IReadOnlyCollection<Guid> accountIds, IReadOnlyCollection<decimal> amounts,
        DateTime from, DateTime to, CancellationToken cancellationToken = default);

    /// <summary>Adds the transaction at the next save.</summary>
    void Stage(Transaction transaction);

    /// <summary>Removes the transaction for good at the next save.</summary>
    void Unstage(Transaction transaction);
}
