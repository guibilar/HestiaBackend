using Hestia.Modules.Finance.Application;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Endpoints;
using Hestia.Modules.Finance.Infrastructure;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Hestia.Platform.Hosting;
using Hestia.Platform.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hestia.Modules.Finance;

/// <summary>
/// The Finance (Money) module: accounts, statement imports, transactions, categories and rules, budgets, and the
/// reports. It was the separate service PersonalFinanceInsightsBackend; the host now runs it in process, in the schema
/// <c>finance</c> of the Hestia database. Its code keeps its layers: Domain, Application (services), Infrastructure (repositories), and Endpoints.
/// </summary>
public sealed class FinanceModule : IModule
{
    public string Name => "Finance";

    public void AddServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddFinanceModule(configuration);

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapFinanceModule();
}

public static class FinanceModuleExtensions
{
    /// <summary>The settings section of the module. <c>Finance:TimeZone</c> overrides the shared zone (T85).</summary>
    public const string SectionName = "Finance";

    /// <summary>Registers everything the Finance module needs, with one call.</summary>
    public static IServiceCollection AddFinanceModule(this IServiceCollection services, IConfiguration configuration)
    {
        // Before the platform's handler (the host adds that one after the modules).
        services.AddExceptionHandler<AccountMismatchHandler>();

        services.AddOptions<ReportOptions>()
            // The shared zone (Hestia:TimeZone, T85), unless Finance:TimeZone overrides it.
            .Configure(options => options.TimeZone = HestiaTimeZone.For(configuration, SectionName))
            .Validate(options => options.IsValid(), $"{HestiaTimeZone.SettingKey} (or {SectionName}:TimeZone) is not a known time zone id.")
            .ValidateOnStart();

        services
            .AddApplication()
            .AddInfrastructure(ImportRules(configuration));
        // The initial rules, when the host starts (after the migrations).
        services.AddHostedService<RuleSeedStartup>();
        // The rows of the GIC payments whose day has come.
        services.AddOptions<GicCashOptions>().Bind(configuration.GetSection(GicCashOptions.SectionName));
        services.AddHostedService<GicCashWorker>();
        // The CPI of Canada for the real returns, read each day.
        services.AddOptions<InflationOptions>().Bind(configuration.GetSection(InflationOptions.SectionName));
        services.AddHostedService<InflationWorker>();

        // What the other modules read (D13).
        services.AddSingleton<IFinanceQueries, FinanceQueries>();
        return services;
    }

    /// <summary>Maps the finance endpoints: /api/Accounts, /api/Transaction, /api/Reports, and the others.</summary>
    public static IEndpointRouteBuilder MapFinanceModule(this IEndpointRouteBuilder endpoints)
    {
        FinanceEndpoints.Map(endpoints);
        return endpoints;
    }

    /// <summary>
    /// The import rules: their own file next to the host (import-rules.json), then the host's configuration, so an
    /// environment variable (<c>Import__...</c>) can still override a rule.
    /// </summary>
    private static IConfiguration ImportRules(IConfiguration configuration) =>
        new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, global::Hestia.Modules.Finance.Infrastructure.DependencyInjection.ImportRulesFile), optional: false)
            .AddConfiguration(configuration)
            .Build();
}
