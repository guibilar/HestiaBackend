using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Application.Services.Interfaces;

public interface IGoalService
{
    /// <summary>By purchase date, with the totals of each plan; the archived ones too.</summary>
    Task<List<GoalOutputDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<GoalOutputDto> AddAsync(GoalInputDto input, CancellationToken cancellationToken = default);
    Task<GoalOutputDto> UpdateAsync(Guid id, GoalInputDto input, CancellationToken cancellationToken = default);

    /// <summary>The plan of the goal today. Nothing is stored.</summary>
    Task<GoalPlan> GetPlanAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>The kept versions of the plan, newest first.</summary>
    Task<List<GoalPlanVersionDto>> GetVersionsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<GoalPlan> GetVersionAsync(Guid id, Guid versionId, CancellationToken cancellationToken = default);

    /// <summary>The newest rate of each bank and term.</summary>
    Task<List<SavingsRateOutputDto>> GetRatesAsync(CancellationToken cancellationToken = default);
    Task<List<SavingsRateOutputDto>> SaveRatesAsync(SavingsRatesInputDto input, CancellationToken cancellationToken = default);
    Task RemoveRateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<SavingsProfileDto> GetProfileAsync(CancellationToken cancellationToken = default);
    Task<SavingsProfileDto> SaveProfileAsync(SavingsProfileInputDto input, CancellationToken cancellationToken = default);

    /// <summary>The years that are entered, this year and the next one.</summary>
    Task<List<SavingsLimitsDto>> GetLimitsAsync(CancellationToken cancellationToken = default);
    Task<SavingsLimitsDto> SaveLimitsAsync(int year, SavingsLimitsInputDto input, CancellationToken cancellationToken = default);
}
