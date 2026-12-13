using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Finance.Infrastructure.Repositories;

public class GicRepository(FinanceDbContext dbContext) : BaseRepository<Gic>(dbContext), IGicRepository
{
    public Task<List<Gic>> GetAllAsync(CancellationToken cancellationToken = default) =>
        DbContext.Gics.AsNoTracking()
            .Include(g => g.Account)
            .Include(g => g.CashAccount)
            .OrderBy(g => g.MaturityDate).ThenBy(g => g.Issuer).ThenBy(g => g.Id)
            .ToListAsync(cancellationToken);

    public Task<Gic?> GetRenewalOfAsync(Guid id, CancellationToken cancellationToken = default) =>
        DbContext.Gics.SingleOrDefaultAsync(g => g.RenewedFromId == id, cancellationToken);
}
