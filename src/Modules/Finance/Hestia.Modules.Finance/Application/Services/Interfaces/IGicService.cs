using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Application.Services.Interfaces;

public interface IGicService
{
    /// <summary>All GICs, matured ones included, by maturity date, with their amounts today.</summary>
    Task<List<GicOutputDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<GicOutputDto> AddAsync(GicInputDto input, CancellationToken cancellationToken = default);
    Task<GicOutputDto> UpdateAsync(Guid id, GicInputDto input, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>The GICs that are not matured, as a ladder.</summary>
    Task<GicLadderReport> GetLadderAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The payments of the issuers from <paramref name="from"/> to <paramref name="to"/> (both included), by day then
    /// issuer: the interest of each period of a GIC that pays it out, and each maturity. Without
    /// <paramref name="from"/>: from today. Without <paramref name="to"/>: to one year after the first day.
    /// </summary>
    Task<List<GicEvent>> GetEventsAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default);

    /// <summary>A ladder calculated from an amount and the rungs. Nothing is stored.</summary>
    GicLadderPreview PreviewLadder(GicLadderPreviewInputDto input);
}
