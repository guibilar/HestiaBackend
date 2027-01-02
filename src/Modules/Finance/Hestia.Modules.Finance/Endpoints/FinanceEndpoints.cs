using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>
/// The Finance endpoints. They keep the paths of the old finance service (/api/Accounts, /api/Transaction, ...), so
/// the clients did not change. A read-only user can call the GET endpoints and the read-only queries.
/// </summary>
public static class FinanceEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        // One group for all: the validation of the request bodies (the data annotations of the input DTOs).
        var finance = endpoints.MapGroup("/api").WithTags("Finance").AddEndpointFilter<InputValidationFilter>();

        AccountEndpoints.Map(finance);
        BudgetEndpoints.Map(finance);
        CategoryEndpoints.Map(finance);
        CategoryRuleEndpoints.Map(finance);
        FlowRuleEndpoints.Map(finance);
        GicEndpoints.Map(finance);
        GoalEndpoints.Map(finance);
        InflationEndpoints.Map(finance);
        ReportEndpoints.Map(finance);
        TagEndpoints.Map(finance);
        TransactionEndpoints.Map(finance);
    }
}
