using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Finance.Infrastructure.Repositories;

public class CategoryRuleRepository(FinanceDbContext dbContext)
    : BaseRepository<CategoryRule>(dbContext), ICategoryRuleRepository
{
    public Task<List<CategoryRule>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return DbContext.CategoryRules.Include(r => r.Category).OrderBy(r => r.Position).ThenBy(r => r.Keyword).ToListAsync(cancellationToken);
    }
}
