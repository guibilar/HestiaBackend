using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Hestia.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// Stores the initial rules (<see cref="RuleSeeder"/>) when the host starts, after the migrations. A module command
/// (the host runs it in place of the web server) does not start it.
/// </summary>
public sealed class RuleSeedStartup(IServiceProvider services, ILogger<RuleSeedStartup> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => services.SeedRulesAsync(logger);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
