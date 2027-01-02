using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Application.Services.Interfaces;

public interface IGicService
{
    /// <summary>All GICs, matured ones included, by maturity date, with their amounts today.</summary>
    Task<List<GicOutputDto>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>True when a GIC has this id.</summary>
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);

    /// <param name="input">The terms.</param>
    /// <param name="goalId">The savings goal that the GIC counts for, or null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    Task<GicOutputDto> AddAsync(GicInputDto input, Guid? goalId = null, CancellationToken cancellationToken = default);
    Task<GicOutputDto> UpdateAsync(Guid id, GicInputDto input, CancellationToken cancellationToken = default);
    /// <summary>Counts a GIC for a savings goal, or takes it off its goal (null).</summary>
    Task<GicOutputDto> SetGoalAsync(Guid id, Guid? goalId, CancellationToken cancellationToken = default);

    Task RemoveAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the GIC that renews the GIC <paramref name="id"/>: the money of that GIC goes into the new one. The new GIC
    /// starts on the maturity date of the old one, or later.
    /// </summary>
    /// <exception cref="ConflictException">The GIC has a renewal already.</exception>
    Task<GicOutputDto> RenewAsync(Guid id, GicInputDto input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that a cashable GIC was cashed on a day (default: today) after its start, before its maturity, and not
    /// after today. From that day on its amounts are the ones of a term that ends on that day.
    /// </summary>
    /// <exception cref="ConflictException">The GIC is not cashable, or was cashed already.</exception>
    Task<GicOutputDto> CashOutAsync(Guid id, GicCashOutInputDto input, CancellationToken cancellationToken = default);

    /// <summary>Takes back a cash out: the GIC runs to its maturity again.</summary>
    /// <exception cref="ConflictException">Its renewal starts before the maturity date.</exception>
    Task<GicOutputDto> UndoCashOutAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>The GICs that are not matured, as a ladder.</summary>
    Task<GicLadderReport> GetLadderAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The payments of the issuers from <paramref name="from"/> to <paramref name="to"/> (both included), by day then
    /// issuer: the interest of each period of a GIC that pays it out, and each maturity. Without
    /// <paramref name="from"/>: from today. Without <paramref name="to"/>: to one year after the first day.
    /// </summary>
    Task<List<GicEvent>> GetEventsAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default);

    /// <summary>The GIC interest that is income of <paramref name="year"/> (default: this year), by the Canadian rules.</summary>
    Task<GicTaxReport> GetTaxAsync(int? year, CancellationToken cancellationToken = default);

    /// <summary>The GICs that are not matured, by issuer and plan, against the CDIC limit.</summary>
    Task<GicInsuranceReport> GetInsuranceAsync(CancellationToken cancellationToken = default);

    /// <summary>What the GICs that are bought earned a year, before and after inflation.</summary>
    Task<GicReturnsReport> GetReturnsAsync(CancellationToken cancellationToken = default);

    /// <summary>A ladder calculated from an amount and the rungs. Nothing is stored.</summary>
    GicLadderPreview PreviewLadder(GicLadderPreviewInputDto input);
}
