using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Application.Services.Interfaces;

public interface INetWorthService
{
    Task<NetWorthReport> GetAsync(CancellationToken cancellationToken = default);
}
