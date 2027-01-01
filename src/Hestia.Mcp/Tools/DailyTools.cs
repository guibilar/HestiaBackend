using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Hestia.Mcp.Tools;

[JsonConverter(typeof(JsonStringEnumConverter<DetailKind>))]
public enum DetailKind
{
    [JsonStringEnumMemberName("document")] Document,
    [JsonStringEnumMemberName("task")] Task,
    [JsonStringEnumMemberName("home_item")] HomeItem,
    [JsonStringEnumMemberName("person")] Person
}

/// <summary>Questions about the day, and about everything that is not money.</summary>
[McpServerToolType]
public sealed class DailyTools(HestiaClient hestia)
{
    private const int PageSize = 20;

    [McpServerTool(Name = "today_overview", ReadOnly = true, OpenWorld = false)]
    [Description("The Today screen: what needs attention, the agenda, the tasks due, and the key numbers of all modules. "
        + "Use it for 'what is going on today?' or 'what needs my attention?'.")]
    public async Task<string> Today(CancellationToken cancellationToken = default) =>
        Result(await hestia.GetAsync("api/today", cancellationToken));

    [McpServerTool(Name = "search", ReadOnly = true, OpenWorld = false)]
    [Description("Searches all of Hestia by words: transactions, GICs, documents (with their scanned text), tasks, home items, people, journal, "
        + "and inbox notes. Use short key words, not a sentence. Then use get_details with the id of a hit.")]
    public async Task<string> Search(
        [Description("One to three key words, for example: kettle warranty.")] string words,
        [Description("Only one module: Money, Documents, Tasks, Home, People, Journal, or Inbox.")] string? module = null,
        CancellationToken cancellationToken = default) =>
        Result(await hestia.GetAsync("api/search", cancellationToken, ("q", words), ("module", Arguments.Optional(module))));

    [McpServerTool(Name = "get_details", ReadOnly = true, OpenWorld = false)]
    [Description("Everything about one document (with its scanned text), task, home item, or person (with contacts, gift ideas, and loans). "
        + "Take the id from an earlier result.")]
    public async Task<string> Details(
        [Description("What the id belongs to.")] DetailKind kind,
        [Description("The id of the row.")] string id,
        CancellationToken cancellationToken = default)
    {
        var path = kind switch
        {
            DetailKind.Document => "api/documents",
            DetailKind.Task => "api/tasks",
            DetailKind.HomeItem => "api/home/items",
            DetailKind.Person => "api/people",
            _ => throw new McpException("This kind is not known.")
        };
        return ToolResult.Of(hestia.Today, await hestia.GetAsync($"{path}/{Arguments.Id(id)}", cancellationToken), ToolResult.MaxTextOfOne);
    }

    [McpServerTool(Name = "calendar", ReadOnly = true, OpenWorld = false)]
    [Description("The calendar between two days: events, and the dated things of all modules (tasks, birthdays, payments, expiry dates).")]
    public async Task<string> Calendar(
        [Description("First day, yyyy-MM-dd. Default: today.")] string? from = null,
        [Description("Last day (included), yyyy-MM-dd. Default: 7 days after the first day.")] string? to = null,
        CancellationToken cancellationToken = default)
    {
        var first = Arguments.Day(from, "from") ?? hestia.Today;
        return Result(await hestia.GetAsync("api/calendar", cancellationToken, ("from", first), ("to", Arguments.Day(to, "to") ?? first.AddDays(7))));
    }

    [McpServerTool(Name = "list_tasks", ReadOnly = true, OpenWorld = false)]
    [Description("The to-dos and repeated home tasks, by due date.")]
    public async Task<string> Tasks(
        [Description("Only one of: today, overdue, upcoming (next 7 days), later, no_date.")] string? due = null,
        [Description("open or done. Default: open.")] string? status = null,
        [Description("Only tasks with these words.")] string? text = null,
        [Description("The page, from 1.")] int page = 1,
        CancellationToken cancellationToken = default) =>
        Result(await hestia.GetAsync("api/tasks", cancellationToken,
            ("due", Arguments.Optional(due) is "no_date" ? "none" : Arguments.Optional(due)), ("status", Arguments.Optional(status) ?? "open"),
            ("q", Arguments.Optional(text)), ("page", Math.Max(page, 1)), ("pageSize", PageSize)));

    [McpServerTool(Name = "timeline", ReadOnly = true, OpenWorld = false)]
    [Description("What happened, day by day, in all modules. Use it for 'what did I do last weekend?'. For plans, use calendar.")]
    public async Task<string> Timeline(
        [Description("The last day to show (included), yyyy-MM-dd. Default: today.")] string? until = null,
        [Description("How many days, 1 to 31. Default: 7.")] int days = 7,
        [Description("Only one module, for example Journal.")] string? module = null,
        CancellationToken cancellationToken = default) =>
        // "before" is the day after the last day of the page.
        Result(await hestia.GetAsync("api/timeline", cancellationToken, ("before", Arguments.Day(until, "until")?.AddDays(1)),
            ("days", Math.Clamp(days, 1, 31)), ("module", Arguments.Optional(module))));

    [McpServerTool(Name = "journal", ReadOnly = true, OpenWorld = false)]
    [Description("The journal of the user. With day: the whole entry of that day. Else: short parts of the entries, newest first.")]
    public async Task<string> Journal(
        [Description("One day, yyyy-MM-dd, for its whole entry.")] string? day = null,
        [Description("Only entries with these words.")] string? text = null,
        [Description("First day, yyyy-MM-dd.")] string? from = null,
        [Description("Last day (included), yyyy-MM-dd.")] string? to = null,
        [Description("The page, from 1.")] int page = 1,
        CancellationToken cancellationToken = default) =>
        Arguments.Day(day, "day") is { } one
            ? ToolResult.Of(hestia.Today, await hestia.GetAsync($"api/journal/entries/{one:yyyy-MM-dd}", cancellationToken), ToolResult.MaxTextOfOne)
            : Result(await hestia.GetAsync("api/journal/entries", cancellationToken, ("q", Arguments.Optional(text)),
                ("from", Arguments.Day(from, "from")), ("to", Arguments.Day(to, "to")), ("page", Math.Max(page, 1)), ("pageSize", PageSize)));

    [McpServerTool(Name = "home_items", ReadOnly = true, OpenWorld = false)]
    [Description("The things in the home: where they are, their value, and their warranty. Without a filter, it also gives the totals per room.")]
    public async Task<string> HomeItems(
        [Description("Only items with these words, for example a brand.")] string? text = null,
        [Description("Only one of: active, expiring (next 30 days), expired.")] string? warranty = null,
        [Description("The page, from 1.")] int page = 1,
        CancellationToken cancellationToken = default)
    {
        var items = await hestia.GetAsync("api/home/items", cancellationToken, ("q", Arguments.Optional(text)),
            ("warranty", Arguments.Optional(warranty)), ("page", Math.Max(page, 1)), ("pageSize", PageSize));
        var result = new JsonObject { ["items"] = items };
        if (Arguments.Optional(text) is null && Arguments.Optional(warranty) is null)
        {
            result["summary"] = await hestia.GetAsync("api/home/summary", cancellationToken);
            result["rooms"] = await hestia.GetAsync("api/home/rooms", cancellationToken);
        }
        return Result(result);
    }

    [McpServerTool(Name = "people", ReadOnly = true, OpenWorld = false)]
    [Description("The people that the user knows. With text: the matching people. Without text: who to contact, the birthdays of the next 30 days, "
        + "and the open loans.")]
    public async Task<string> People(
        [Description("A name, a group, or other words about the person.")] string? text = null,
        CancellationToken cancellationToken = default) =>
        Arguments.Optional(text) is { } words
            ? Result(await hestia.GetAsync("api/people", cancellationToken, ("q", words), ("pageSize", PageSize)))
            : Result(new JsonObject
            {
                ["summary"] = await hestia.GetAsync("api/people/summary", cancellationToken),
                ["openLoans"] = await hestia.GetAsync("api/people/loans", cancellationToken)
            });

    [McpServerTool(Name = "documents", ReadOnly = true, OpenWorld = false)]
    [Description("The stored documents: receipts, warranties, leases, tax slips, insurance, and manuals. Use get_details for the text of one.")]
    public async Task<string> Documents(
        [Description("Words in the title, the notes, or the scanned text.")] string? text = null,
        [Description("Only one of: Receipt, Warranty, Lease, Tax, Insurance, Manual, Other.")] string? kind = null,
        [Description("true: only documents that expire soon.")] bool expiring_soon = false,
        [Description("The page, from 1.")] int page = 1,
        CancellationToken cancellationToken = default) =>
        Result(await hestia.GetAsync("api/documents", cancellationToken, ("q", Arguments.Optional(text)), ("kind", Arguments.Optional(kind)),
            ("expiring", expiring_soon ? "soon" : null), ("page", Math.Max(page, 1)), ("pageSize", PageSize)));

    [McpServerTool(Name = "inbox", ReadOnly = true, OpenWorld = false)]
    [Description("The quick notes and emails that the user did not sort yet, newest first.")]
    public async Task<string> Inbox(
        [Description("The page, from 1.")] int page = 1,
        CancellationToken cancellationToken = default) =>
        Result(await hestia.GetAsync("api/inbox", cancellationToken, ("page", Math.Max(page, 1)), ("pageSize", PageSize)));

    private string Result(JsonNode? result) => ToolResult.Of(hestia.Today, result);
}
