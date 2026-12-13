using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Abstractions;

public interface IGicRepository : IBaseRepository<Gic>
{
    /// <summary>All GICs with their accounts, by maturity date then issuer. Not tracked.</summary>
    Task<List<Gic>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>The GIC that renews this one, or null. Tracked.</summary>
    Task<Gic?> GetRenewalOfAsync(Guid id, CancellationToken cancellationToken = default);
}
