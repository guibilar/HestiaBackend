using System.Net;
using Hestia.Modules.Alerts.Application;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Alerts.Domain;
using Hestia.Modules.Finance.Contracts;
using Hestia.Testing;
using static Hestia.Modules.Alerts.Tests.AlertsHost;

namespace Hestia.Modules.Alerts.Tests;

/// <summary>A person dismisses an alert: it stays away until there is news about it.</summary>
public sealed class DismissTests
{
    private const string Unsorted = "money.unsorted";

    private static UncategorisedReport Count(int count) => new() { TransactionCount = count };

    private static async Task<AlertDto> AlertAsync(HttpClient client, string key, bool refresh = false) =>
        Assert.Single((await GetAlertsAsync(client, refresh)).Alerts, alert => alert.Id == key);

    private static async Task DismissAsync(HttpClient client, Guid alertId) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"{AlertsPath}/{alertId}/dismiss", null)).StatusCode);

    [Fact]
    public async Task ADismissedAlert_StaysAway_AlsoAfterACheck_AndUndoBringsItBack()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Start(finance, new TestClock(FinanceData.Now));
        var client = factory.CreateClient();
        var alert = await AlertAsync(client, Unsorted);

        await DismissAsync(client, alert.AlertId);
        await DismissAsync(client, alert.AlertId);

        Assert.DoesNotContain((await GetAlertsAsync(client)).Alerts, a => a.Id == Unsorted);
        Assert.DoesNotContain((await GetAlertsAsync(client, refresh: true)).Alerts, a => a.Id == Unsorted);
        var row = Assert.Single(await RowsAsync(factory), r => r.Key == Unsorted);
        Assert.Equal((FinanceData.Now, (DateTimeOffset?)null), (row.DismissedAt, row.ResolvedAt));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{AlertsPath}/{alert.AlertId}/dismiss")).StatusCode);
        Assert.Equal(alert.AlertId, (await AlertAsync(client, Unsorted)).AlertId);
    }

    [Fact]
    public async Task OneMoreThing_BringsADismissedAlertBack_AsANewAlert()
    {
        await using var finance = FinanceData.Fake();
        finance.Uncategorised = Count(3);
        var clock = new TestClock(FinanceData.Now);
        await using var factory = Start(finance, clock);
        var client = factory.CreateClient();
        var first = await AlertAsync(client, Unsorted);
        await DismissAsync(client, first.AlertId);

        // Fewer: no news.
        finance.Uncategorised = Count(2);
        Assert.DoesNotContain((await GetAlertsAsync(client, refresh: true)).Alerts, a => a.Id == Unsorted);

        finance.Uncategorised = Count(4);
        clock.Now = FinanceData.Now.AddHours(1);
        var second = await AlertAsync(client, Unsorted, refresh: true);

        Assert.NotEqual(first.AlertId, second.AlertId);
        Assert.Equal((clock.Now, AlertValue.Count(4)), (second.RaisedAt, second.Values["count"]));
        Assert.Equal(clock.Now, Assert.Single(await RowsAsync(factory), r => r.Id == first.AlertId).ResolvedAt);
    }

    [Fact]
    public async Task AConditionThatEndsAndStartsAgain_BringsItBack()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Start(finance, new TestClock(FinanceData.Now));
        var client = factory.CreateClient();
        await DismissAsync(client, (await AlertAsync(client, Unsorted)).AlertId);

        finance.Uncategorised = Count(0);
        await GetAlertsAsync(client, refresh: true);
        finance.Uncategorised = Count(1);

        await AlertAsync(client, Unsorted, refresh: true);
    }

    [Fact]
    public async Task AnUnknownAlert_Is404_AndAReadOnlyUserCannotDismiss()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Start(finance, new TestClock(FinanceData.Now));
        var client = factory.CreateClient();
        var alert = await AlertAsync(client, Unsorted);
        var readOnly = factory.CreateClient();
        readOnly.DefaultRequestHeaders.Add(TestSignIn.ReadOnlyHeader, "yes");

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{AlertsPath}/{Guid.NewGuid()}/dismiss", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{AlertsPath}/{Guid.NewGuid()}/dismiss")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.PostAsync($"{AlertsPath}/{alert.AlertId}/dismiss", null)).StatusCode);
        await AlertAsync(client, Unsorted);
    }

    public static TheoryData<string, AlertSeverity, AlertValue, AlertValue, bool> News => new()
    {
        // The days late grow each day, and a budget fills up: no news.
        { "days", AlertSeverity.Warning, AlertValue.Count(3), AlertValue.Count(4), false },
        { "used", AlertSeverity.Warning, AlertValue.Percent(101), AlertValue.Percent(120), false },
        { "date", AlertSeverity.Warning, AlertValue.Day(new DateOnly(2026, 9, 1)), AlertValue.Day(new DateOnly(2026, 9, 1)), false },
        // The next renewal, one more thing, more severe.
        { "date", AlertSeverity.Warning, AlertValue.Day(new DateOnly(2026, 9, 1)), AlertValue.Day(new DateOnly(2026, 10, 1)), true },
        { "count", AlertSeverity.Warning, AlertValue.Count(3), AlertValue.Count(4), true },
        { "count", AlertSeverity.Warning, AlertValue.Count(3), AlertValue.Count(2), false },
        { "days", AlertSeverity.Bad, AlertValue.Count(3), AlertValue.Count(3), true },
    };

    [Theory]
    [MemberData(nameof(News), DisableDiscoveryEnumeration = true)]
    public void HasNews(string name, AlertSeverity severity, AlertValue before, AlertValue now, bool expected)
    {
        var dismissed = new Alert
        {
            Severity = AlertSeverity.Warning,
            Values = AlertValuesJson.Write(new Dictionary<string, AlertValue> { [name] = before })
        };
        var candidate = new AlertCandidate("x.y", "k", "T", "t", new Dictionary<string, AlertValue> { [name] = now }, severity, null, "0");

        Assert.Equal(expected, AlertDismissal.HasNews(dismissed, candidate));
    }
}
