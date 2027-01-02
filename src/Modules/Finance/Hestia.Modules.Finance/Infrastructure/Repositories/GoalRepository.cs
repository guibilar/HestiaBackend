using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Finance.Infrastructure.Repositories;

public class GoalRepository(FinanceDbContext dbContext) : BaseRepository<SavingsGoal>(dbContext), IGoalRepository
{
    public Task<List<SavingsGoal>> GetAllAsync(CancellationToken cancellationToken = default) =>
        DbContext.SavingsGoals.OrderBy(g => g.PurchaseDate).ThenBy(g => g.Name).ThenBy(g => g.Id).ToListAsync(cancellationToken);

    public Task<List<GoalPlanVersion>> GetVersionsAsync(Guid goalId, CancellationToken cancellationToken = default) =>
        DbContext.GoalPlanVersions.AsNoTracking().Where(v => v.GoalId == goalId)
            .OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).ToListAsync(cancellationToken);

    public Task<string?> GetLastCalculationIdAsync(Guid goalId, CancellationToken cancellationToken = default) =>
        DbContext.GoalPlanVersions.Where(v => v.GoalId == goalId)
            .OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id)
            .Select(v => (string?)v.CalculationId).FirstOrDefaultAsync(cancellationToken);

    public void AddVersion(GoalPlanVersion version) => DbContext.GoalPlanVersions.Add(version);

    public Task<List<SavingsRate>> GetRatesAsync(CancellationToken cancellationToken = default) =>
        DbContext.SavingsRates.OrderByDescending(r => r.EffectiveDate).ToListAsync(cancellationToken);

    public void AddRate(SavingsRate rate) => DbContext.SavingsRates.Add(rate);

    public void RemoveRate(SavingsRate rate) => DbContext.SavingsRates.Remove(rate);

    public Task<SavingsProfile?> GetProfileAsync(CancellationToken cancellationToken = default) =>
        DbContext.SavingsProfiles.SingleOrDefaultAsync(p => p.Id == SavingsProfile.TheId, cancellationToken);

    public void AddProfile(SavingsProfile profile) => DbContext.SavingsProfiles.Add(profile);

    public Task<List<SavingsLimits>> GetLimitsAsync(CancellationToken cancellationToken = default) =>
        DbContext.SavingsLimits.OrderBy(l => l.Year).ToListAsync(cancellationToken);

    public void AddLimits(SavingsLimits limits) => DbContext.SavingsLimits.Add(limits);
}
