using System.Globalization;
using System.Text.RegularExpressions;
using Hestia.Modules.Alerts.Contracts;

namespace Hestia.Modules.Alerts.Application.Push;

/// <summary>
/// The text of an alert with its values in place, for a push notification. The clients format the values themselves;
/// a notification has no client, so the host does it here, as the web app does (Canadian English, dollars).
/// </summary>
public static partial class AlertText
{
    /// <summary>What an amount shows as when amounts are hidden.</summary>
    public const string HiddenAmount = "•••";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-CA");

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    public static string Render(string text, IReadOnlyDictionary<string, AlertValue> values, bool showAmounts) =>
        Placeholder().Replace(text, match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? Format(value, showAmounts) : match.Value);

    public static string Format(AlertValue value, bool showAmounts) => value.Type switch
    {
        AlertValueType.Money => !showAmounts ? HiddenAmount : (value.Number ?? 0).ToString("C2", Culture),
        AlertValueType.Count => (value.Number ?? 0).ToString("#,0", Culture),
        AlertValueType.Percent => (value.Number ?? 0).ToString("0.#", Culture) + "%",
        AlertValueType.Date => value.Date?.ToString("MMM d, yyyy", Culture) ?? string.Empty,
        _ => value.Text ?? string.Empty
    };
}
