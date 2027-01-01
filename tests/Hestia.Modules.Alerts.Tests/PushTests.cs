using System.Collections.Concurrent;
using System.Net;
using Hestia.Modules.Alerts.Application;
using Hestia.Modules.Alerts.Application.Push;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Alerts.Domain;
using Hestia.Modules.Alerts.Infrastructure;
using Hestia.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Alerts.Tests;

/// <summary>Push notifications of new alerts through ntfy (Alerts:Push).</summary>
public sealed class PushTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 15, 0, 0, TimeSpan.Zero);

    /// <summary>Keeps the messages; fails while <see cref="Fail"/> is set.</summary>
    private sealed class FakeSender : IPushSender
    {
        public ConcurrentQueue<PushMessage> Sent { get; } = new();
        public bool Fail { get; set; }

        public Task SendAsync(PushMessage message, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new HttpRequestException("Connection refused");
            }
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private static readonly Dictionary<string, string?> On = new()
    {
        ["Alerts:Push:Enabled"] = "true",
        ["Alerts:Push:Server"] = "https://ntfy.example.ts.net",
        ["Alerts:Push:Topic"] = "hestia-alerts",
        ["Alerts:Push:AppUrl"] = "https://hestia.example.ts.net/"
    };

    private static HestiaApiFactory Host(FakeFinance finance, FakeSender sender, Dictionary<string, string?>? settings = null) =>
        AlertsHost.Start(finance, new TestClock(Now), settings ?? On, services =>
        {
            // The tests run the notifier themselves.
            foreach (var worker in services.Where(s => s.ImplementationType == typeof(PushWorker)).ToList())
            {
                services.Remove(worker);
            }
            services.RemoveAll<IPushSender>();
            services.AddSingleton<IPushSender>(sender);
        });

    private static Alert Row(string key, AlertSeverity severity, DateTimeOffset raisedAt, string text = "Text",
        IReadOnlyDictionary<string, AlertValue>? values = null) => new()
    {
        Id = Guid.CreateVersion7(),
        Source = "Test",
        Module = "Test",
        Key = key,
        Kind = "test",
        Severity = severity,
        Title = $"Title {key}",
        Text = text,
        Values = AlertValuesJson.Write(values ?? new Dictionary<string, AlertValue>()),
        Link = "/money/budgets",
        SortKey = key,
        RaisedAt = raisedAt,
        UpdatedAt = raisedAt
    };

    private static Task AddAsync(HestiaApiFactory factory, params Alert[] alerts) =>
        factory.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AlertsDbContext>();
            db.Alerts.AddRange(alerts);
            return await db.SaveChangesAsync();
        });

    private static Task<PushResult> PassAsync(HestiaApiFactory factory) =>
        factory.Services.GetRequiredService<PushNotifier>().SendPendingAsync(CancellationToken.None);

    [Fact]
    public async Task ANewAlert_IsSentOnce_WithItsValues_TheAmountHidden_AndALink()
    {
        await using var finance = new FakeFinance();
        var sender = new FakeSender();
        await using var factory = Host(finance, sender);
        await AddAsync(factory,
            Row("budget", AlertSeverity.Bad, Now.AddMinutes(-5), "{budget} is at {percent}: {spent} of {limit}, since {day}",
                new Dictionary<string, AlertValue>
                {
                    ["budget"] = AlertValue.Plain("Groceries"),
                    ["percent"] = AlertValue.Percent(120),
                    ["spent"] = AlertValue.Money(612.5m),
                    ["limit"] = AlertValue.Money(500),
                    ["day"] = AlertValue.Day(new DateOnly(2026, 12, 1))
                }),
            Row("warning", AlertSeverity.Warning, Now.AddMinutes(-1)),
            // Not sent: below the limit, resolved, too old, sent already, or dismissed.
            Row("neutral", AlertSeverity.Neutral, Now.AddMinutes(-1)),
            Row("resolved", AlertSeverity.Bad, Now.AddMinutes(-3)),
            Row("old", AlertSeverity.Bad, Now.AddDays(-2)),
            Row("sent", AlertSeverity.Bad, Now.AddMinutes(-2)),
            Row("dismissed", AlertSeverity.Bad, Now.AddMinutes(-2)));
        await factory.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AlertsDbContext>();
            (await db.Alerts.SingleAsync(a => a.Key == "resolved")).ResolvedAt = Now;
            (await db.Alerts.SingleAsync(a => a.Key == "sent")).NotifiedAt = Now.AddMinutes(-1);
            (await db.Alerts.SingleAsync(a => a.Key == "dismissed")).DismissedAt = Now.AddMinutes(-1);
            return await db.SaveChangesAsync();
        });

        var first = await PassAsync(factory);
        var second = await PassAsync(factory);

        Assert.Equal(new PushResult(2, 0), first);
        Assert.Equal(new PushResult(0, 0), second);
        var messages = sender.Sent.ToList();
        Assert.Equal(["Title budget", "Title warning"], messages.Select(m => m.Title));
        Assert.Equal("Groceries is at 120%: ••• of •••, since Dec 1, 2026", messages[0].Text);
        Assert.Equal(AlertSeverity.Bad, messages[0].Severity);
        Assert.Equal("https://hestia.example.ts.net/money/budgets", messages[0].Link);
    }

    [Fact]
    public async Task AFailedSend_IsTriedAgain_AtTheNextPass()
    {
        await using var finance = new FakeFinance();
        var sender = new FakeSender { Fail = true };
        await using var factory = Host(finance, sender);
        await AddAsync(factory, Row("one", AlertSeverity.Warning, Now.AddMinutes(-1)), Row("two", AlertSeverity.Warning, Now));

        Assert.Equal(new PushResult(0, 1), await PassAsync(factory));
        sender.Fail = false;
        Assert.Equal(new PushResult(2, 0), await PassAsync(factory));
        Assert.Equal(2, sender.Sent.Count);
    }

    [Fact]
    public async Task WhenPushIsOff_NothingIsSent_AndTheTestEndpointSaysSo()
    {
        await using var finance = new FakeFinance();
        var sender = new FakeSender();
        await using var factory = Host(finance, sender, new Dictionary<string, string?>());
        await AddAsync(factory, Row("one", AlertSeverity.Bad, Now));

        Assert.Equal(new PushResult(0, 0), await PassAsync(factory));
        var test = await factory.CreateClient().PostAsync($"{AlertsHost.AlertsPath}/push/test", null);
        Assert.Equal(HttpStatusCode.BadRequest, test.StatusCode);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task TheTestEndpoint_SendsOneNotification()
    {
        await using var finance = new FakeFinance();
        var sender = new FakeSender();
        await using var factory = Host(finance, sender);

        var test = await factory.CreateClient().PostAsync($"{AlertsHost.AlertsPath}/push/test", null);

        Assert.Equal(HttpStatusCode.NoContent, test.StatusCode);
        Assert.Equal("Push notifications work.", Assert.Single(sender.Sent).Text);
    }

    [Fact]
    public void TheValues_AreFormatted_AsTheWebAppDoes()
    {
        Assert.Equal("$1,234.50", AlertText.Format(AlertValue.Money(1234.5m), showAmounts: true));
        Assert.Equal(AlertText.HiddenAmount, AlertText.Format(AlertValue.Money(1234.5m), showAmounts: false));
        Assert.Equal("1,200", AlertText.Format(AlertValue.Count(1200), showAmounts: false));
        Assert.Equal("Jun 30, 2026", AlertText.Format(AlertValue.Day(new DateOnly(2026, 6, 30)), showAmounts: false));
        Assert.Equal("{unknown} stays", AlertText.Render("{unknown} stays", new Dictionary<string, AlertValue>(), true));
    }

    [Fact]
    public void TheSettings_NeedAServerAndATopic_WhenPushIsOn()
    {
        Assert.True(new PushOptions().IsValid());
        Assert.False(new PushOptions { Enabled = true, Topic = "hestia" }.IsValid());
        Assert.False(new PushOptions { Enabled = true, Server = "https://ntfy.sh", Topic = "a/b" }.IsValid());
        Assert.False(new PushOptions { Enabled = true, Server = "ftp://ntfy.sh", Topic = "hestia" }.IsValid());
        Assert.True(new PushOptions { Enabled = true, Server = "https://ntfy.sh", Topic = "hestia_alerts-1" }.IsValid());
        Assert.False(new PushOptions().Sends(AlertSeverity.Neutral));
        Assert.True(new PushOptions { MinSeverity = AlertSeverity.Bad }.Sends(AlertSeverity.Bad));
        Assert.False(new PushOptions { MinSeverity = AlertSeverity.Bad }.Sends(AlertSeverity.Warning));
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Ntfy_GetsThePost_WithTheTitle_ThePriority_TheLink_AndTheToken()
    {
        var recorder = new Recorder();
        var options = new PushOptions { Enabled = true, Server = "https://ntfy.example.ts.net/", Topic = "hestia", Token = "tk_secret" };
        var sender = new NtfyPushSender(new HttpClient(recorder), new FixedOptions(options));

        await sender.SendAsync(new PushMessage("Budget over: Café", "Text", AlertSeverity.Bad, "https://hestia.example/x"), CancellationToken.None);

        var request = recorder.Request!;
        Assert.Equal("https://ntfy.example.ts.net/hestia", request.RequestUri!.ToString());
        Assert.Equal("Text", recorder.Body);
        Assert.Equal("=?UTF-8?B?QnVkZ2V0IG92ZXI6IENhZsOp?=", request.Headers.GetValues("Title").Single());
        Assert.Equal("high", request.Headers.GetValues("Priority").Single());
        Assert.Equal("https://hestia.example/x", request.Headers.GetValues("Click").Single());
        Assert.Equal("Bearer tk_secret", request.Headers.Authorization!.ToString());
    }

    private sealed class FixedOptions(PushOptions value) : IOptionsMonitor<PushOptions>
    {
        public PushOptions CurrentValue => value;

        public PushOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<PushOptions, string?> listener) => null;
    }
}
