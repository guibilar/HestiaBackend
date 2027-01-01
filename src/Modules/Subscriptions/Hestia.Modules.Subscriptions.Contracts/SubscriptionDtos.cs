namespace Hestia.Modules.Subscriptions.Contracts;

/// <summary>What the user decided about a recurring payment.</summary>
public enum SubscriptionDecision
{
    /// <summary>Not decided yet: Finance found it, and the user has not looked at it.</summary>
    New,

    /// <summary>A subscription that the user follows: its renewals are on the Calendar, with a reminder if asked.</summary>
    Tracked,

    /// <summary>Not a subscription (for example a transfer to savings): it stays out of the totals and the reminders.</summary>
    Ignored
}

/// <summary>
/// A recurring payment that Finance found (<c>IFinanceQueries.GetRecurringAsync</c>), with what the user decided about it.
/// </summary>
/// <param name="Id">Stable for the same merchant and cadence (a hash): the id in the URLs.</param>
/// <param name="Merchant">The merchant as Finance names it, for example <c>NETFLIX.COM</c>.</param>
/// <param name="Name">The name that the user gave it, else the merchant.</param>
/// <param name="Cadence"><c>Weekly</c>, <c>Biweekly</c>, <c>Monthly</c>, <c>Quarterly</c>, or <c>Yearly</c>.</param>
/// <param name="PaymentStatus"><c>Active</c>, <c>Late</c> (past due), or <c>Stopped</c> (no charge for a period: cancelled, most likely).</param>
/// <param name="RemindDaysBefore">A reminder (an alert) this many days before each charge, or null for none.</param>
public sealed record SubscriptionDto(
    string Id,
    string Merchant,
    string Name,
    string Cadence,
    decimal Amount,
    bool VariableAmount,
    DateOnly LastDate,
    DateOnly NextDate,
    decimal MonthlyCost,
    decimal YearlyCost,
    string PaymentStatus,
    SubscriptionCategoryDto? Category,
    SubscriptionPriceChangeDto? PriceChange,
    SubscriptionDecision Decision,
    int? RemindDaysBefore,
    string? Notes);

/// <summary>The category of the latest charge.</summary>
/// <param name="Color">"#RRGGBB".</param>
public sealed record SubscriptionCategoryDto(Guid Id, string Name, string Color);

/// <summary>A fixed price that changed with the latest charge.</summary>
public sealed record SubscriptionPriceChangeDto(decimal From, decimal To, DateOnly Since);

/// <summary>
/// The answer of <c>GET /api/subscriptions</c>: the new ones first, then the tracked ones, then the ignored ones; in each
/// group the most expensive a year first.
/// </summary>
/// <param name="TrackedMonthly">What the tracked subscriptions that are not stopped cost a month.</param>
/// <param name="TrackedYearly">The same, a year.</param>
/// <param name="NewCount">The payments to look at (decision New, not stopped).</param>
public sealed record SubscriptionListDto(
    IReadOnlyList<SubscriptionDto> Items,
    decimal TrackedMonthly,
    decimal TrackedYearly,
    int NewCount);

/// <summary>The body of <c>PUT /api/subscriptions/{id}</c>.</summary>
/// <param name="Decision"><c>Tracked</c> or <c>Ignored</c>. To go back to <c>New</c>, use DELETE.</param>
/// <param name="Name">A name to show in place of the merchant (at most 100 characters), or null.</param>
/// <param name="RemindDaysBefore">0 to 60: a reminder that many days before each charge (0: on the day). Null: none.</param>
/// <param name="Notes">At most 1000 characters, for example how to cancel it.</param>
public sealed record SubscriptionRequest(SubscriptionDecision Decision, string? Name = null, int? RemindDaysBefore = null, string? Notes = null);

public static class SubscriptionLimits
{
    public const int MaxNameLength = 100;
    public const int MaxNotesLength = 1000;
    public const int MaxRemindDaysBefore = 60;
}
