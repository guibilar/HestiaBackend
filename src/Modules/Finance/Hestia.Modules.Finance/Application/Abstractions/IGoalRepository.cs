using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Abstractions;

/// <summary>The savings goals with their plan versions, and the rates, the profile and the limits that the plans use.</summary>
public interface IGoalRepository : IBaseRepository<SavingsGoal>
{
    /// <summary>By purchase date, then name. Tracked.</summary>
    Task<List<SavingsGoal>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Newest first. Not tracked.</summary>
    Task<List<GoalPlanVersion>> GetVersionsAsync(Guid goalId, CancellationToken cancellationToken = default);
    Task<string?> GetLastCalculationIdAsync(Guid goalId, CancellationToken cancellationToken = default);
    void AddVersion(GoalPlanVersion version);

    /// <summary>All rates of all banks, the newest day first. Tracked.</summary>
    Task<List<SavingsRate>> GetRatesAsync(CancellationToken cancellationToken = default);
    void AddRate(SavingsRate rate);
    void RemoveRate(SavingsRate rate);

    /// <summary>Null before the first save. Tracked.</summary>
    Task<SavingsProfile?> GetProfileAsync(CancellationToken cancellationToken = default);
    void AddProfile(SavingsProfile profile);

    /// <summary>By year. Tracked.</summary>
    Task<List<SavingsLimits>> GetLimitsAsync(CancellationToken cancellationToken = default);
    void AddLimits(SavingsLimits limits);
}
