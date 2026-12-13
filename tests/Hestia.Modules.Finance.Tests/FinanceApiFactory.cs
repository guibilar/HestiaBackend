using Hestia.Modules.Finance.Infrastructure.Persistence;
using Hestia.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hestia.Modules.Finance.Tests;

/// <summary>
/// The real host (<see cref="HestiaApiFactory"/>) for the finance tests: all modules, a private database, and every
/// request signed in. It adds shortcuts to the finance tables.
/// </summary>
public class FinanceApiFactory(
    Action<IServiceCollection>? configureServices = null,
    bool signedIn = true,
    IReadOnlyDictionary<string, string?>? settings = null) : HestiaApiFactory(settings, configureServices, signedIn)
{
    /// <summary>The connection string of the test database on PostgreSQL; null on the in-memory provider.</summary>
    public string? ConnectionString
    {
        get
        {
            using var scope = Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Database;
            return database.IsRelational() ? database.GetConnectionString() : null;
        }
    }

    /// <summary>Stores rows in the finance tables.</summary>
    public async Task SeedAsync(Action<FinanceDbContext> seed)
    {
        // The host must run first: it creates the tables.
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        seed(db);
        await db.SaveChangesAsync();
    }

    public async Task<T> QueryAsync<T>(Func<FinanceDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<FinanceDbContext>());
    }
}
