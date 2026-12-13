using System.Text.Json.Serialization;
using Hestia.Modules.Finance.Application;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Endpoints;
using Hestia.Modules.Finance.Infrastructure;
using Hestia.Modules.Finance.Infrastructure.Persistence;
using Hestia.Platform.Hosting;
using Hestia.Platform.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hestia.Modules.Finance;

/// <summary>
/// The Finance (Money) module: accounts, statement imports, transactions, categories and rules, budgets, and the
/// reports. It was the separate service PersonalFinanceInsightsBackend; the host now runs it in process, in the schema
/// <c>finance</c> of the Hestia database. Its code keeps its layers and its namespaces (see the project file).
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
        // The finance endpoints are controllers. Their JSON options are their own (the host's options are for the
        // minimal APIs of the other modules).
        services.AddControllers(options => options.Conventions.Add(new FinanceApiDescription()))
            .AddApplicationPart(typeof(FinanceModule).Assembly)
            .AddJsonOptions(options =>
            {
                // Enums by name only: a number ("status": 7) would otherwise be accepted as a value no enum has, and stored.
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
                options.JsonSerializerOptions.Converters.Add(new CalendarDateConverter());
            });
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

        // What the other modules read (D13).
        services.AddSingleton<IFinanceQueries, FinanceQueries>();
        return services;
    }

    /// <summary>Maps the finance endpoints (the controllers): /api/Accounts, /api/Transaction, /api/Reports, and the others.</summary>
    public static IEndpointRouteBuilder MapFinanceModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllers();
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

    /// <summary>
    /// Keeps the finance controllers out of the host's OpenAPI document (/openapi/v1.json): it describes the minimal
    /// APIs of the other modules, and the clients have their own models of the finance answers.
    /// </summary>
    private sealed class FinanceApiDescription : IControllerModelConvention
    {
        public void Apply(ControllerModel controller)
        {
            if (controller.ControllerType.Assembly == typeof(FinanceModule).Assembly)
            {
                controller.ApiExplorer.IsVisible = false;
                // [ApiController] has made each action visible already.
                foreach (var action in controller.Actions)
                {
                    action.ApiExplorer.IsVisible = false;
                }
            }
        }
    }
}
