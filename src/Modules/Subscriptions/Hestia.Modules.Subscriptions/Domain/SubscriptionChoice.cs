using Hestia.Modules.Subscriptions.Contracts;
using Hestia.Platform.Domain;

namespace Hestia.Modules.Subscriptions.Domain;

/// <summary>
/// What the user decided about one recurring payment. Finance finds the payments again at each read (no copy is kept
/// here), so a choice is found by <see cref="PaymentId"/>: a hash of the merchant and the cadence.
/// </summary>
public class SubscriptionChoice : BaseEntity
{
    public const int MaxKeyLength = 300;
    public const int PaymentIdLength = 16;

    /// <summary>The id of the payment (<c>SubscriptionKeys.IdOf</c>), unique.</summary>
    public string PaymentId { get; set; } = string.Empty;

    /// <summary>The text that the id is a hash of, to read in the database: <c>merchant|cadence</c>.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary><see cref="SubscriptionDecision.Tracked"/> or <see cref="SubscriptionDecision.Ignored"/>.</summary>
    public SubscriptionDecision Decision { get; set; }

    public string? Name { get; set; }
    public int? RemindDaysBefore { get; set; }
    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
