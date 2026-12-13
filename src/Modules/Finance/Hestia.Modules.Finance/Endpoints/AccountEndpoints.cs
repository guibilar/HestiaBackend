using Hestia.Modules.Finance.Application.Models;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>The bank accounts, cards and investments statements are imported into, and the balances entered for them.</summary>
public static class AccountEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var accounts = finance.MapGroup("/Accounts");

        accounts.MapGet("", async (IAccountService service, ReportingCalendar calendar, CancellationToken cancellationToken) =>
            {
                var all = await service.GetAllAsync(cancellationToken);
                var year = calendar.Today().Year;
                return all.Select(account => account.ToOutput(year)).ToList();
            })
            .WithName("ListAccounts")
            .WithSummary("All accounts, by kind (chequing, savings, credit card, investment) then name.");

        accounts.MapPost("", async Task<Created<AccountOutputDto>> (AccountInputDto account, IAccountService service, ReportingCalendar calendar,
                CancellationToken cancellationToken) =>
            {
                var result = await service.AddAsync(account.Type!.Value, Details(account), cancellationToken);
                return TypedResults.Created((string?)null, result.ToOutput(calendar.Today().Year));
            })
            .WithName("AddAccount")
            .WithSummary("Adds an account. A name that exists gets 409.");

        accounts.MapPut("/{id:guid}", async (Guid id, AccountUpdateDto account, IAccountService service, ReportingCalendar calendar,
                CancellationToken cancellationToken) =>
                (await service.UpdateAsync(id, Details(account), cancellationToken)).ToOutput(calendar.Today().Year))
            .WithName("UpdateAccount")
            .WithSummary("Renames the account, corrects its statement format, or sets its plan and room; its kind can't change.");

        accounts.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, IAccountService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteAccount")
            .WithSummary("Deletes an account without transactions (and its balances); one with transactions (deleted ones included) gives 409.");

        accounts.MapGet("/{id:guid}/Balances", async (Guid id, IAccountService service, CancellationToken cancellationToken) =>
                (await service.GetBalancesAsync(id, cancellationToken)).Select(balance => balance.ToOutput()).ToList())
            .WithName("ListAccountBalances")
            .WithSummary("The balances entered for the account, newest first.");

        accounts.MapPost("/{id:guid}/Balances", async (Guid id, AccountBalanceInputDto balance, IAccountService service,
                CancellationToken cancellationToken) =>
                (await service.SetBalanceAsync(id, balance.Date!.Value, balance.Amount!.Value, cancellationToken)).ToOutput())
            .WithName("SetAccountBalance")
            .WithSummary("Its balance at the end of a day, replacing one entered for that day before.");

        accounts.MapDelete("/{id:guid}/Balances/{balanceId:guid}", async Task<NoContent> (Guid id, Guid balanceId, IAccountService service,
                CancellationToken cancellationToken) =>
            {
                await service.RemoveBalanceAsync(id, balanceId, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteAccountBalance")
            .WithSummary("Deletes one balance of the account.");
    }

    private static AccountDetails Details(AccountUpdateDto account) =>
        new(account.Name, account.Format, account.Plan, account.ContributionRoom, account.ContributionRoomYear);
}
