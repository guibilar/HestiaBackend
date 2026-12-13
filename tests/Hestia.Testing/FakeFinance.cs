using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Finance.Contracts.Inputs;
using Finance.Contracts.Outputs;
using Finance.Contracts.Reports;
using Finance.Domain.Common;
using Hestia.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Hestia.Testing;

/// <summary>
/// A stand-in for the Finance module, as the other modules see it: an <see cref="IFinanceQueries"/> that the host uses
/// in place of the real one (<see cref="HostSettings"/>). A test gives the answers as JSON in the shapes of the finance
/// API, one per finance path, so each call has a method and a path (for example <c>POST /api/Transaction/Filter</c>
/// for <see cref="IFinanceQueries.FilterTransactionsAsync"/>). The fake records each call. An answer with a status of
/// 400 or more is a failed call (<see cref="FakeFinanceException"/>).
/// <para>A host without a fake has the real Finance module, with no data.</para>
/// </summary>
public sealed class FakeFinance : IFinanceQueries, IAsyncDisposable
{
    /// <summary>The host setting that holds the id of the fake.</summary>
    public const string Setting = "Testing:FakeFinance";

    private static readonly ConcurrentDictionary<string, FakeFinance> Fakes = new(StringComparer.Ordinal);
    private static readonly IServiceProvider NoServices = new ServiceCollection().BuildServiceProvider();

    /// <summary>The JSON of the finance API: camel case, enums by name. A filter leaves out the values that it does not set.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // A test answer has only the fields that the test needs.
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                type =>
                {
                    foreach (var property in type.Properties)
                    {
                        property.IsRequired = false;
                    }
                }
            }
        }
    };

    private readonly string _id = Guid.NewGuid().ToString("N");
    private readonly ConcurrentQueue<FinanceRequest> _requests = new();

    private FakeFinance(Func<HttpContext, Task> respond)
    {
        Respond = respond;
        Fakes[_id] = this;
    }

    /// <summary>The answer to each call. The default: <see cref="DefaultResponseAsync"/>.</summary>
    public Func<HttpContext, Task> Respond { get; set; }

    /// <summary>The calls that reached the fake.</summary>
    public IReadOnlyList<FinanceRequest> Requests => _requests.ToList();

    public static Task<FakeFinance> StartAsync(Func<HttpContext, Task>? respond = null) =>
        Task.FromResult(new FakeFinance(respond ?? DefaultResponseAsync));

    /// <summary>Settings for <see cref="HestiaApiFactory"/> that put this fake in the place of the Finance module's queries.</summary>
    public Dictionary<string, string?> HostSettings(IReadOnlyDictionary<string, string?>? more = null)
    {
        var settings = new Dictionary<string, string?> { [Setting] = _id };
        foreach (var (key, value) in more ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }
        return settings;
    }

    /// <summary>The fake of these host settings, or null when the host has the real Finance module.</summary>
    public static FakeFinance? For(IReadOnlyDictionary<string, string?>? settings) =>
        settings is not null && settings.TryGetValue(Setting, out var id) && id is not null && Fakes.TryGetValue(id, out var fake)
            ? fake
            : null;

    /// <summary>Finance without data: no accounts, and an empty object for each other answer.</summary>
    public static Task DefaultResponseAsync(HttpContext context)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(context.Request.Path == "/api/Accounts" ? "[]" : "{}");
    }

    public Task<PaginatedList<TransactionOutputDto>> FilterTransactionsAsync(TransactionFilterDto filter, CancellationToken cancellationToken = default) =>
        CallAsync<PaginatedList<TransactionOutputDto>>("POST", "/api/Transaction/Filter", filter, cancellationToken);

    public async Task<bool> TransactionExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        (await FilterTransactionsAsync(new TransactionFilterDto { TransactionId = id, Page = 1, PageSize = 1 }, cancellationToken)).TotalCount > 0;

    public Task<PaginatedList<BudgetOutputDto>> FilterBudgetsAsync(BudgetFilterDto filter, CancellationToken cancellationToken = default) =>
        CallAsync<PaginatedList<BudgetOutputDto>>("POST", "/api/Budget/Filter", filter, cancellationToken);

    public Task<List<AccountOutputDto>> GetAccountsAsync(CancellationToken cancellationToken = default) =>
        CallAsync<List<AccountOutputDto>>("GET", "/api/Accounts", null, cancellationToken);

    public Task<RecurringReport> GetRecurringAsync(CancellationToken cancellationToken = default) =>
        CallAsync<RecurringReport>("GET", "/api/Reports/recurring", null, cancellationToken);

    public Task<UncategorisedReport> GetUncategorisedAsync(CancellationToken cancellationToken = default) =>
        CallAsync<UncategorisedReport>("GET", "/api/Reports/uncategorised", null, cancellationToken);

    public Task<ReviewReport> GetReviewAsync(int? year, int? month, CancellationToken cancellationToken = default)
    {
        var query = string.Join('&', new[] { year is null ? null : $"year={year}", month is null ? null : $"month={month}" }.Where(part => part is not null));
        return CallAsync<ReviewReport>("GET", "/api/Reports/review" + (query.Length == 0 ? "" : "?" + query), null, cancellationToken);
    }

    public Task<MonthlyCategorizedGraphData> GetCurrentMonthSpendingAsync(CancellationToken cancellationToken = default) =>
        CallAsync<MonthlyCategorizedGraphData>("GET", "/api/Reports/current-month-categorized-graph", null, cancellationToken);

    public Task<MonthlyCategorizedGraphData> GetMonthlySpendingAsync(CancellationToken cancellationToken = default) =>
        CallAsync<MonthlyCategorizedGraphData>("GET", "/api/Reports/monthly-categorized-graph", null, cancellationToken);

    public Task<CashFlowReport> GetCashFlowAsync(CancellationToken cancellationToken = default) =>
        CallAsync<CashFlowReport>("GET", "/api/Reports/cash-flow", null, cancellationToken);

    public Task<NetWorthReport> GetNetWorthAsync(CancellationToken cancellationToken = default) =>
        CallAsync<NetWorthReport>("GET", "/api/Reports/net-worth", null, cancellationToken);

    private async Task<T> CallAsync<T>(string method, string target, object? body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var json = body is null ? "" : JsonSerializer.Serialize(body, body.GetType(), Json);
        _requests.Enqueue(new FinanceRequest(method, target, json));

        var query = target.IndexOf('?', StringComparison.Ordinal);
        var context = new DefaultHttpContext { RequestServices = NoServices, RequestAborted = cancellationToken };
        context.Request.Method = method;
        context.Request.Path = query < 0 ? target : target[..query];
        context.Request.QueryString = query < 0 ? QueryString.Empty : new QueryString(target[query..]);
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        if (body is not null)
        {
            context.Request.ContentType = "application/json";
        }
        using var answer = new MemoryStream();
        context.Response.Body = answer;

        await Respond(context);

        if (context.Response.StatusCode >= StatusCodes.Status400BadRequest)
        {
            throw new FakeFinanceException(method, target, context.Response.StatusCode);
        }
        return JsonSerializer.Deserialize<T>(answer.ToArray(), Json)
            ?? throw new FakeFinanceException(method, target, context.Response.StatusCode);
    }

    public ValueTask DisposeAsync()
    {
        Fakes.TryRemove(_id, out _);
        return ValueTask.CompletedTask;
    }
}

/// <summary>A call to the fake.</summary>
/// <param name="Target">The finance path and query string of the call.</param>
/// <param name="Body">The filter of the call as JSON (camel case, without the values that are not set), or empty.</param>
public sealed record FinanceRequest(string Method, string Target, string Body);

/// <summary>A finance call that failed: the test answered with a status of 400 or more.</summary>
public sealed class FakeFinanceException(string method, string target, int status)
    : Exception($"The fake finance answered {status} to {method} {target}.")
{
    public int Status { get; } = status;
}
