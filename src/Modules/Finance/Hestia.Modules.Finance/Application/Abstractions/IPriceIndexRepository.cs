using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Abstractions;

public interface IPriceIndexRepository
{
    /// <summary>All months, oldest first. Tracked: changes are saved by <see cref="SaveChangesAsync"/>.</summary>
    Task<List<PriceIndex>> GetAllAsync(CancellationToken cancellationToken = default);

    void Add(PriceIndex month);
    void Remove(PriceIndex month);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
