using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Finance.Infrastructure.Repositories;

public class PriceIndexRepository(FinanceDbContext dbContext) : IPriceIndexRepository
{
    public Task<List<PriceIndex>> GetAllAsync(CancellationToken cancellationToken = default) =>
        dbContext.PriceIndexes.OrderBy(p => p.Month).ToListAsync(cancellationToken);

    public void Add(PriceIndex month) => dbContext.PriceIndexes.Add(month);

    public void Remove(PriceIndex month) => dbContext.PriceIndexes.Remove(month);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => dbContext.SaveChangesAsync(cancellationToken);
}
