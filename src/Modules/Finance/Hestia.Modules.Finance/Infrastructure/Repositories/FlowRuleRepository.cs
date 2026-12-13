using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Finance.Infrastructure.Repositories;

public class FlowRuleRepository(FinanceDbContext dbContext) : BaseRepository<FlowRule>(dbContext), IFlowRuleRepository
{
    public Task<List<FlowRule>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return DbContext.FlowRules.OrderBy(r => r.Keyword).ToListAsync(cancellationToken);
    }
}
