using System.Security.Cryptography;
using System.Text;
using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Subscriptions.Application;

/// <summary>
/// The stable id of a recurring payment. Finance finds the payments again at each read, so the id is a hash of what stays
/// the same: the merchant (trimmed, upper case) and the cadence. When two payments have the same merchant and cadence (two
/// plans at the same store), the amount is added to tell them apart.
/// </summary>
public static class SubscriptionKeys
{
    public static IReadOnlyList<(string Id, string Key, RecurringPayment Payment)> Of(IEnumerable<RecurringPayment> payments)
    {
        var list = payments.ToList();
        var counts = list.GroupBy(BaseKey).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<(string, string, RecurringPayment)>(list.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var payment in list)
        {
            var key = BaseKey(payment);
            if (counts[key] > 1)
            {
                key = $"{key}|{payment.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}";
            }
            // Two payments with the same merchant, cadence, and amount: only the first one (Finance lists the active ones
            // first) can have a decision.
            if (!seen.Add(key))
            {
                continue;
            }
            result.Add((IdOf(key), key, payment));
        }
        return result;
    }

    public static string BaseKey(RecurringPayment payment)
    {
        var merchant = string.Join(' ', payment.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        if (merchant.Length > 250)
        {
            merchant = merchant[..250];
        }
        return $"{merchant}|{payment.Cadence}";
    }

    public static string IdOf(string key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..Domain.SubscriptionChoice.PaymentIdLength];
}
