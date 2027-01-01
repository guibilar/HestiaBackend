using System.Globalization;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Hestia.Mcp;

/// <summary>
/// Reads the arguments that a model gives. Small models often send "" or "null" for an argument that they do not need, so
/// the optional arguments are texts, and those count as not given.
/// </summary>
public static class Arguments
{
    public const string Periods =
        "this_week, last_week, this_month, last_month, last_30_days, last_90_days, last_12_months, this_year, last_year, or all";

    public static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().ToLowerInvariant() is "null" or "none" or "undefined" ? null : value.Trim();

    public static DateOnly? Day(string? value, string name) =>
        Optional(value) is not { } text ? null
        : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day
        : throw new McpException($"{name} must be a day such as 2026-12-31, not '{text}'.");

    /// <summary>The id of a row. Search, Today, and the timeline give it with a prefix: <c>tasks.task.&lt;id&gt;</c>.</summary>
    public static Guid Id(string? value) =>
        Guid.TryParse(value?.Split('.')[^1], out var id) ? id : throw new McpException("id must be the id of a row from an earlier result.");

    /// <summary>The first and the last day (both included). Given days win over the period; null: no limit.</summary>
    public static (DateOnly? From, DateOnly? To) Range(string? period, string? from, string? to, DateOnly today, string standard)
    {
        var first = Day(from, "from");
        var last = Day(to, "to");
        if (first > last)
        {
            throw new McpException("from must not be after to.");
        }
        if (first is not null || last is not null)
        {
            return (first, last);
        }
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateOnly(today.Year, today.Month, 1);
        var year = new DateOnly(today.Year, 1, 1);
        return (Optional(period) ?? standard).ToLowerInvariant().Replace(' ', '_') switch
        {
            "this_week" => (monday, today),
            "last_week" => (monday.AddDays(-7), monday.AddDays(-1)),
            "this_month" => (month, today),
            "last_month" => (month.AddMonths(-1), month.AddDays(-1)),
            "last_30_days" => (today.AddDays(-29), today),
            "last_90_days" => (today.AddDays(-89), today),
            "last_12_months" => (today.AddYears(-1).AddDays(1), today),
            "this_year" => (year, today),
            "last_year" => (year.AddYears(-1), year.AddDays(-1)),
            "all" => (null, null),
            var other => throw new McpException($"period '{other}' is not known. Use {Periods}, or give from and to.")
        };
    }

    /// <summary>The id of the row with this name (any letter case), or with the only name that contains it.</summary>
    public static string? IdOfName(JsonNode? rows, string? name, string what)
    {
        if (Optional(name) is not { } wanted)
        {
            return null;
        }
        var all = (rows as JsonArray ?? []).Select(row => (Id: (string?)row?["id"], Name: (string?)row?["name"] ?? "")).ToList();
        var exact = all.Where(row => row.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        var found = exact.Count > 0 ? exact : all.Where(row => row.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count == 1
            ? found[0].Id
            : throw new McpException($"There is no single {what} '{wanted}'. Use one of: {string.Join(", ", all.Select(row => row.Name))}.");
    }
}
