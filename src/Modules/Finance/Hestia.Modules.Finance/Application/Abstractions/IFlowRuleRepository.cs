using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Abstractions;

public interface IFlowRuleRepository : IBaseRepository<FlowRule>
{
    /// <summary>Tracked, by keyword.</summary>
    Task<List<FlowRule>> GetAllAsync(CancellationToken cancellationToken = default);
}
