using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Import;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Infrastructure.Import;
using Hestia.Modules.Finance.Infrastructure.Inflation;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Hestia.Modules.Finance.Infrastructure.Repositories;
using Hestia.Platform.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Finance.Infrastructure;

public static class DependencyInjection
{
    /// <summary>File with the bank import rules, copied next to the host and the CLI (both reference this project).</summary>
    public const string ImportRulesFile = "import-rules.json";

    /// <param name="services">The services.</param>
    /// <param name="import">The configuration with the section <see cref="ImportOptions.SectionName"/> (import-rules.json).</param>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration import)
    {
        // The module's own schema in the Hestia database. Durable events: an event is never lost after the commit.
        services.AddModuleDbContext<FinanceDbContext>(FinanceDbContext.SchemaName, database => database.UseDurableEvents());

        services.AddOptions<ImportOptions>()
            .Bind(import.GetSection(ImportOptions.SectionName));

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IBudgetRepository, BudgetRepository>();
        services.AddScoped<ICategoryRuleRepository, CategoryRuleRepository>();
        services.AddScoped<IFlowRuleRepository, FlowRuleRepository>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<IGicRepository, GicRepository>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<IPriceIndexRepository, PriceIndexRepository>();
        // The CPI from the Bank of Canada (Finance:Inflation).
        services.AddHttpClient<IInflationSource, BankOfCanadaValet>((provider, http) =>
        {
            var options = provider.GetRequiredService<IOptions<InflationOptions>>().Value;
            http.BaseAddress = options.BaseAddress;
            http.Timeout = options.Timeout;
        });
        services.AddScoped<IStatementParser, CibcCsvParser>();
        services.AddScoped<IStatementParser, NeoCsvParser>();
        services.AddScoped<IStatementParser, WealthsimplePdfParser>();
        services.AddScoped<IStatementParser, EqBankCsvParser>();
        return services;
    }
}
