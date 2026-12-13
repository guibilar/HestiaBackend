using Hestia.Modules.Finance.Application.Models;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Abstractions;

public interface ICategoryRepository : IBaseRepository<Category>
{
    /// <summary>Tracked, by name.</summary>
    Task<List<Category>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The name of each category, not tracked. To read the names in the middle of a change: a category that the context
    /// starts to track then would take back the transactions that the change moved away from it.
    /// </summary>
    Task<Dictionary<Guid, string>> GetNamesAsync(CancellationToken cancellationToken = default);

    /// <summary>By name, with how many transactions (deleted ones included) and rules use each.</summary>
    Task<List<CategorySummary>> GetSummariesAsync(CancellationToken cancellationToken = default);

    Task<CategorySummary> GetSummaryAsync(Category category, CancellationToken cancellationToken = default);

    /// <summary>The ones of these ids that exist, by name.</summary>
    Task<List<Category>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the category after moving its transactions (deleted ones included) and rules to <paramref name="targetId"/>;
    /// budgets that counted it stop counting it. All of it or nothing.
    /// </summary>
    /// <returns>The transactions moved.</returns>
    Task<List<Transaction>> RemoveMovingUsageAsync(Category category, Guid targetId, CancellationToken cancellationToken = default);
}
