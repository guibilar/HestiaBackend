using System.Text.Json;
using Hestia.Api.Events;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Sample;
using Hestia.Modules.Sample.Contracts;
using Hestia.Modules.Sample.Infrastructure;
using Hestia.Platform.Events;
using Hestia.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Api.Tests;

/// <summary>
/// T80: the alerts of the host itself (module <c>System</c>): a stuck module outbox. The other
/// alert sources are removed, so the tests do not need finance.
/// </summary>
public class SystemAlertTests
{
    /// <summary>A clock that a test can move.</summary>
    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset Start = new(2026, 10, 14, 15, 0, 0, TimeSpan.Zero);

    private static HestiaApiFactory Host(Dictionary<string, string?> settings, TimeProvider? clock = null) =>
        new(settings, services =>
        {
            foreach (var source in services.Where(s => s.ServiceType == typeof(IAlertSource) &&
                         s.ImplementationType != typeof(SystemHealthAlerts)).ToList())
            {
                services.Remove(source);
            }
            if (clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(clock);
            }
        });

    // --- system.outbox-stuck.<schema> ---

    [Fact]
    public async Task AStuckOutboxRow_RaisesABadAlert_WithTheFix_AndItResolves_WhenTheRowCanGoAgain()
    {
        await using var factory = Host(new Dictionary<string, string?>
        {
            [SampleModuleExtensions.DurableEventsSetting] = "true",
            // The sender is off, so the test controls the row.
            ["Events:Outbox:Enabled"] = "false",
            ["Alerts:TimeZone"] = "America/Edmonton"
        });
        var client = factory.CreateClient();
        var row = await AddRowAsync(factory, attempts: 10);
        await AddRowAsync(factory, attempts: 3);

        await CheckAsync(factory);
        var list = await AlertsAsync(client);

        var alert = Assert.Single(list.Alerts, a => a.Id == "system.outbox-stuck.sample");
        Assert.Equal(("System", "outbox-stuck", AlertSeverity.Bad, (string?)null), (alert.Module, alert.Kind, alert.Severity, alert.Link));
        Assert.Contains("retry-outbox {schema}", alert.Text);
        // Only the row at MaxAttempts counts.
        Assert.Equal(AlertValue.Count(1), alert.Values["count"]);
        Assert.Equal(AlertValue.Plain("sample"), alert.Values["schema"]);
        Assert.Equal(AlertValue.Count(10), alert.Values["attempts"]);
        Assert.Equal(new AlertModuleDto("System", 900, AlertModuleStatus.Complete), Assert.Single(list.Modules));
        // No broker in this host, so no broker alert.
        Assert.DoesNotContain(list.Alerts, a => a.Id == SystemHealthAlerts.BrokerKey);

        // What retry-outbox does: the row can go again.
        await SetAttemptsAsync(factory, row, 0);
        await CheckAsync(factory);

        Assert.DoesNotContain((await AlertsAsync(client)).Alerts, a => a.Module == "System");
    }

    [Fact]
    public async Task AnEmptyOutbox_GivesNoAlert()
    {
        await using var factory = Host(new Dictionary<string, string?> { [SampleModuleExtensions.DurableEventsSetting] = "true" });
        var client = factory.CreateClient();

        var list = await AlertsAsync(client, refresh: true);

        Assert.DoesNotContain(list.Alerts, a => a.Module == "System");
        Assert.Equal(AlertModuleStatus.Complete, Assert.Single(list.Modules, m => m.Module == "System").Status);
    }

    // --- system.broker-down ---

    // --- Helpers ---

    private static Task CheckAsync(HestiaApiFactory factory) =>
        factory.Services.GetRequiredService<IAlertChecks>().CheckAsync(SystemHealthAlerts.SourceName);

    private static async Task<AlertList> AlertsAsync(HttpClient client, bool refresh = false) =>
        await (await client.GetAsync(refresh ? "/api/alerts?refresh=true" : "/api/alerts")).ReadAsync<AlertList>();

    private static Task<long> AddRowAsync(HestiaApiFactory factory, int attempts) =>
        factory.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<SampleDbContext>();
            var @event = new SampleItemCreated(Guid.NewGuid(), "Kettle", DateTimeOffset.UtcNow);
            var row = new OutboxMessage
            {
                EventType = typeof(SampleItemCreated).FullName!,
                Payload = JsonSerializer.Serialize(@event),
                RaisedAt = DateTimeOffset.UtcNow,
                Attempts = attempts,
                NextAttemptAt = DateTimeOffset.UtcNow.AddHours(1),
                LastError = "It failed."
            };
            db.Set<OutboxMessage>().Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        });

    private static Task<int> SetAttemptsAsync(HestiaApiFactory factory, long id, int attempts) =>
        factory.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<SampleDbContext>();
            var row = await db.Set<OutboxMessage>().SingleAsync(r => r.Id == id);
            row.Attempts = attempts;
            return await db.SaveChangesAsync();
        });

    private static async Task EventuallyAsync(Func<bool> condition, string what, TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (!condition())
        {
            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException($"Waited in vain: {what}.");
            }
            await Task.Delay(50);
        }
    }
}
