using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Abstractions;

public interface ICategoryRuleRepository : IBaseRepository<CategoryRule>
{
    /// <summary>Tracked, by position.</summary>
    Task<List<CategoryRule>> GetAllAsync(CancellationToken cancellationToken = default);
}
