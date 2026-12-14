using System.ComponentModel.DataAnnotations;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>
/// <see cref="IFinanceQueries"/> for the other modules: the same services and the same mapping as the endpoints.
/// Each call has its own service scope, and so its own DbContext: a caller can run some calls at the same time (one
/// DbContext cannot), and the finance change tracker never mixes with the caller's.
/// </summary>
public sealed class FinanceQueries(IServiceScopeFactory scopes) : IFinanceQueries
{
    public Task<PaginatedList<TransactionOutputDto>> FilterTransactionsAsync(TransactionFilterDto filter, CancellationToken cancellationToken = default)
    {
        Validate(filter);
        return InScope(async services =>
        {
            var page = await services.GetRequiredService<ITransactionService>().FilterAsync(WholeDays(filter), cancellationToken);
            return page.Map(TransactionMapping.ToOutput);
        });
    }

    public async Task<bool> TransactionExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        (await FilterTransactionsAsync(new TransactionFilterDto { TransactionId = id, Page = 1, PageSize = 1 }, cancellationToken)).TotalCount > 0;

    public Task<PaginatedList<BudgetOutputDto>> FilterBudgetsAsync(BudgetFilterDto filter, CancellationToken cancellationToken = default)
    {
        Validate(filter);
        return InScope(async services =>
        {
            var page = await services.GetRequiredService<IBudgetService>().FilterAsync(filter, cancellationToken);
            return page.Map(BudgetMapping.ToOutput);
        });
    }

    public Task<List<AccountOutputDto>> GetAccountsAsync(CancellationToken cancellationToken = default) =>
        InScope(async services =>
        {
            var accounts = await services.GetRequiredService<IAccountService>().GetAllAsync(cancellationToken);
            var year = services.GetRequiredService<ReportingCalendar>().Today().Year;
            return accounts.Select(account => account.ToOutput(year)).ToList();
        });

    public Task<RecurringReport> GetRecurringAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IInsightService>().GetRecurringAsync(cancellationToken));

    public Task<UncategorisedReport> GetUncategorisedAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IInsightService>().GetUncategorisedAsync(cancellationToken));

    public Task<ReviewReport> GetReviewAsync(int? year, int? month, CancellationToken cancellationToken = default)
    {
        if (year is null && month is not null)
        {
            throw new InvalidInputException("year", "Choose the month's year too.");
        }
        return InScope(services => services.GetRequiredService<IReviewService>().GetReviewAsync(year, month, cancellationToken));
    }

    public Task<MonthlyCategorizedGraphData> GetCurrentMonthSpendingAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IReportService>().GenerateCurrentMonthCategorizedGraphDataAsync(cancellationToken));

    public Task<MonthlyCategorizedGraphData> GetMonthlySpendingAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IReportService>().GenerateMonthlySpendCategorizedGraphDataAsync(cancellationToken));

    public Task<CashFlowReport> GetCashFlowAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IReportService>().GenerateCashFlowReportAsync(cancellationToken));

    public Task<NetWorthReport> GetNetWorthAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<INetWorthService>().GetAsync(cancellationToken));

    public Task<GicLadderReport> GetGicLadderAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IGicService>().GetLadderAsync(cancellationToken));

    public Task<GicInsuranceReport> GetGicInsuranceAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IGicService>().GetInsuranceAsync(cancellationToken));

    public Task<List<GicOutputDto>> GetGicsAsync(CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IGicService>().GetAllAsync(cancellationToken));

    public Task<bool> GicExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IGicService>().ExistsAsync(id, cancellationToken));

    public Task<List<GicEvent>> GetGicEventsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        InScope(services => services.GetRequiredService<IGicService>().GetEventsAsync(from, to, cancellationToken));

    /// <summary>
    /// The filter as the transaction list reads it: the start day from its midnight (UTC), and the whole end day. The
    /// transaction endpoint and <see cref="FilterTransactionsAsync"/> both use it. It returns a copy.
    /// </summary>
    public static TransactionFilterDto WholeDays(TransactionFilterDto filter)
    {
        var days = new TransactionFilterDto
        {
            TransactionId = filter.TransactionId,
            TransactionType = filter.TransactionType,
            AccountType = filter.AccountType,
            AccountId = filter.AccountId,
            Flow = filter.Flow,
            StartDate = filter.StartDate,
            EndDate = filter.EndDate,
            Description = filter.Description,
            CategoryId = filter.CategoryId,
            BudgetId = filter.BudgetId,
            TagId = filter.TagId,
            Hidden = filter.Hidden,
            SortBy = filter.SortBy,
            SortDirection = filter.SortDirection,
            Page = filter.Page,
            PageSize = filter.PageSize
        };
        if (days.StartDate.HasValue)
        {
            days.StartDate = DateTime.SpecifyKind(days.StartDate.Value.Date, DateTimeKind.Utc);
        }
        if (days.EndDate.HasValue)
        {
            // The repository compares with "<", so move to the next day to include the whole end date.
            // The last representable day has no next day: it means no upper bound.
            var endDate = days.EndDate.Value.Date;
            days.EndDate = endDate < DateTime.MaxValue.Date
                ? DateTime.SpecifyKind(endDate.AddDays(1), DateTimeKind.Utc)
                : null;
        }
        return days;
    }

    private async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> query)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await query(scope.ServiceProvider);
    }

    /// <summary>The checks that model validation does for a request body (the ranges of the page and the page size).</summary>
    private static void Validate(object filter)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(filter, new ValidationContext(filter), results, validateAllProperties: true))
        {
            var first = results[0];
            throw new InvalidInputException(first.MemberNames.FirstOrDefault() ?? "filter", first.ErrorMessage ?? "The filter is not valid.");
        }
    }
}
