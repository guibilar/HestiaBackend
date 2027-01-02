using Hestia.Modules.Finance.Application.Events;
using Hestia.Modules.Finance.Application.Goals;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Application.Services;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace Hestia.Modules.Finance.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<IStatementImportService, StatementImportService>();
        services.AddScoped<TransactionRules>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IInsightService, InsightService>();
        services.AddScoped<IForecastService, ForecastService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<RecurringPayments>();
        services.AddScoped<IBudgetService, BudgetService>();
        services.AddScoped<ICategoryRuleService, CategoryRuleService>();
        services.AddScoped<IFlowRuleService, FlowRuleService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<ITagService, TagService>();
        services.AddScoped<INetWorthService, NetWorthService>();
        services.AddScoped<IGicService, GicService>();
        services.AddScoped<GicCash>();
        services.AddScoped<IGoalService, GoalService>();
        services.AddScoped<GoalPlans>();
        services.AddScoped<IInflationService, InflationService>();
        services.AddSingleton<InflationStatus>();
        services.AddSingleton<ReportingCalendar>();
        // The finance events (T04): the finance DbContext raises them as module events in each save.
        services.AddScoped<FinanceEventCollector>();
        services.AddScoped<IFinanceEvents>(provider => provider.GetRequiredService<FinanceEventCollector>());
        services.AddScoped<FinanceChanges>();
        return services;
    }
}
