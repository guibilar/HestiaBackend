using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Calendar.Contracts;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Subscriptions.Application;
using Hestia.Modules.Subscriptions.Contracts;
using Hestia.Testing;

namespace Hestia.Modules.Subscriptions.Tests;

/// <summary>
/// The Subscriptions module: the recurring payments of Finance (<see cref="FakeFinance"/>) with the decisions of the user,
/// the renewal and review alerts, and the charges on the Calendar.
/// </summary>
public class SubscriptionTests
{
    private const string Api = "/api/subscriptions";

    /// <summary>Noon UTC on September 15th, 2026: five days before the next charge of <see cref="FinanceData.Payment"/>.</summary>
    private static readonly DateTimeOffset Now = new(2026, 9, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheList_HasEachPayment_NewFirst_WithTheTrackedTotals()
    {
        await using var finance = Finance();
        await using var factory = Host(finance);
        using var client = factory.CreateClient();

        var list = await ListAsync(client);
        Assert.Equal(3, list.Items.Count);
        Assert.Equal(2, list.NewCount);
        Assert.Equal(0m, list.TrackedYearly);
        var netflix = Assert.Single(list.Items, i => i.Merchant == "NETFLIX.COM");
        Assert.Equal((SubscriptionDecision.New, "Monthly", new DateOnly(2026, 9, 20), "Active"),
            (netflix.Decision, netflix.Cadence, netflix.NextDate, netflix.PaymentStatus));
        Assert.Equal(new SubscriptionPriceChangeDto(16.49m, 18.99m, new DateOnly(2026, 8, 20)), netflix.PriceChange);

        await PutAsync(client, netflix.Id, new SubscriptionRequest(SubscriptionDecision.Tracked, " Netflix ", 7, "Cancel in the app."));
        list = await ListAsync(client);
        Assert.Equal(1, list.NewCount);
        Assert.Equal((18.99m, 227.88m), (list.TrackedMonthly, list.TrackedYearly));
        Assert.Equal(SubscriptionDecision.New, list.Items[0].Decision);
        var tracked = Assert.Single(list.Items, i => i.Id == netflix.Id);
        Assert.Equal((SubscriptionDecision.Tracked, "Netflix", 7, "Cancel in the app."),
            (tracked.Decision, tracked.Name, tracked.RemindDaysBefore, tracked.Notes));
    }

    [Fact]
    public async Task TheId_StaysTheSame_WhenFinanceFindsThePaymentAgain()
    {
        await using var finance = Finance();
        await using var factory = Host(finance);
        using var client = factory.CreateClient();
        var id = (await ListAsync(client)).Items.Single(i => i.Merchant == "NETFLIX.COM").Id;
        await PutAsync(client, id, new SubscriptionRequest(SubscriptionDecision.Ignored));

        // A new read of the spending: the same merchant in other spacing and letter case, at a new price.
        var again = FinanceData.Payment("netflix.com ", Utc(2026, 9, 20));
        again.Amount = 20.99m;
        again.NextDate = Utc(2026, 10, 20);
        finance.Recurring = new RecurringReport { Payments = [again] };

        var item = Assert.Single((await ListAsync(client)).Items);
        Assert.Equal((id, SubscriptionDecision.Ignored), (item.Id, item.Decision));
    }

    [Fact]
    public async Task ADelete_MakesThePaymentNewAgain()
    {
        await using var finance = Finance();
        await using var factory = Host(finance);
        using var client = factory.CreateClient();
        var id = (await ListAsync(client)).Items[0].Id;
        await PutAsync(client, id, new SubscriptionRequest(SubscriptionDecision.Ignored));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Api}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Api}/{id}")).StatusCode);
        Assert.Equal(SubscriptionDecision.New, (await ListAsync(client)).Items.Single(i => i.Id == id).Decision);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Api}/not-an-id")).StatusCode);
    }

    [Fact]
    public async Task APaymentThatFinanceDoesNotFind_IsNotFound_AndBadInput_IsRefused()
    {
        await using var finance = Finance();
        await using var factory = Host(finance);
        using var client = factory.CreateClient();
        var id = (await ListAsync(client)).Items[0].Id;

        var missing = await client.PutAsJsonAsync($"{Api}/0123456789abcdef", new SubscriptionRequest(SubscriptionDecision.Tracked), HestiaApiFactory.Json);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        await TestHost.AssertBadRequestAsync(await client.PutAsJsonAsync($"{Api}/{id}",
            new SubscriptionRequest(SubscriptionDecision.New), HestiaApiFactory.Json), "decision");
        await TestHost.AssertBadRequestAsync(await client.PutAsJsonAsync($"{Api}/{id}",
            new SubscriptionRequest(SubscriptionDecision.Tracked, RemindDaysBefore: 61), HestiaApiFactory.Json), "remindDaysBefore");
        await TestHost.AssertBadRequestAsync(await client.PutAsJsonAsync($"{Api}/{id}",
            new SubscriptionRequest(SubscriptionDecision.Tracked, Name: new string('n', 101)), HestiaApiFactory.Json), "name");
        await TestHost.AssertBadRequestAsync(await client.PutAsJsonAsync($"{Api}/{id}",
            new SubscriptionRequest(SubscriptionDecision.Tracked, Notes: new string('n', 1001)), HestiaApiFactory.Json), "notes");
    }

    [Fact]
    public async Task ATrackedSubscription_WithAReminder_IsARenewalAlert_AndNewPayments_AreAReviewAlert()
    {
        await using var finance = Finance();
        await using var factory = Host(finance);
        using var client = factory.CreateClient();
        var items = (await ListAsync(client)).Items;
        var netflix = items.Single(i => i.Merchant == "NETFLIX.COM").Id;
        // The charge is in 5 days: a reminder 7 days before is due.
        await PutAsync(client, netflix, new SubscriptionRequest(SubscriptionDecision.Tracked, "Netflix", 7));

        var alerts = await Wait.UntilAsync(() => AlertsAsync(client), a => a.Count == 2);

        var renewal = Assert.Single(alerts, a => a.Kind == "renewal");
        Assert.Equal(($"subscriptions.renewal.{netflix}", "{name} renews on {date}: {amount}", AlertSeverity.Warning, "/subscriptions"),
            (renewal.Id, renewal.Text, renewal.Severity, renewal.Link));
        Assert.Equal(AlertValue.Day(new DateOnly(2026, 9, 20)), renewal.Values["date"]);
        Assert.Equal(AlertValue.Plain("Netflix"), renewal.Values["name"]);
        Assert.Equal(AlertValue.Money(18.99m), renewal.Values["amount"]);
        // GYM is new; OLD BOX is stopped, so it is not to review.
        var review = Assert.Single(alerts, a => a.Kind == "new-subscriptions");
        Assert.Equal(("subscriptions.new", "{count} new recurring payment to review", AlertValue.Count(1)),
            (review.Id, review.Text, review.Values["count"]));

        // A reminder 3 days before is not due yet, and an ignored payment is not to review.
        await PutAsync(client, netflix, new SubscriptionRequest(SubscriptionDecision.Tracked, "Netflix", 3));
        await PutAsync(client, items.Single(i => i.Merchant == "GYM").Id, new SubscriptionRequest(SubscriptionDecision.Ignored));
        Assert.Empty(await Wait.UntilAsync(() => AlertsAsync(client), a => a.Count == 0));
    }

    [Fact]
    public async Task TheCharges_OfTrackedSubscriptions_AreOnTheCalendar()
    {
        await using var finance = Finance();
        await using var factory = Host(finance);
        using var client = factory.CreateClient();
        var items = (await ListAsync(client)).Items;
        var netflix = items.Single(i => i.Merchant == "NETFLIX.COM").Id;
        await PutAsync(client, netflix, new SubscriptionRequest(SubscriptionDecision.Tracked, "Netflix"));
        // A stopped payment has no next charge, even when tracked.
        await PutAsync(client, items.Single(i => i.Merchant == "OLD BOX").Id, new SubscriptionRequest(SubscriptionDecision.Tracked));

        var response = await client.GetAsync("/api/calendar?from=2026-09-01&to=2026-11-30");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var calendar = await response.ReadAsync<CalendarDto>();

        var charges = calendar.Items.Where(i => i.Module == "Subscriptions").ToList();
        Assert.Equal(new[] { new DateOnly(2026, 9, 20), new DateOnly(2026, 10, 20), new DateOnly(2026, 11, 20) }, charges.Select(c => c.StartDate));
        Assert.All(charges, c => Assert.Equal(("Netflix renews", SubscriptionsCalendar.Kind, "/subscriptions"), (c.Title, c.Kind, c.Link)));
        Assert.Equal($"subscriptions.charge.{netflix}.20261020", charges[1].Id);
    }

    [Theory]
    [InlineData(RecurringCadence.Weekly, "2026-01-15", 2, "2026-01-29")]
    [InlineData(RecurringCadence.Biweekly, "2026-01-15", 1, "2026-01-29")]
    [InlineData(RecurringCadence.Monthly, "2026-01-31", 1, "2026-02-28")]
    [InlineData(RecurringCadence.Quarterly, "2026-01-31", 1, "2026-04-30")]
    [InlineData(RecurringCadence.Yearly, "2026-01-31", 1, "2027-01-31")]
    public void TheCharges_StepByTheCadence(RecurringCadence cadence, string first, int n, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), SubscriptionsCalendar.Step(DateOnly.Parse(first), cadence, n));

    [Fact]
    public void TwoPlans_AtTheSameMerchant_HaveTwoIds()
    {
        var a = FinanceData.Payment("STORE", Utc(2026, 8, 1));
        var b = FinanceData.Payment("STORE", Utc(2026, 8, 1));
        b.Amount = 5m;
        var keys = SubscriptionKeys.Of([a, b]);
        Assert.Equal(2, keys.Select(k => k.Id).Distinct().Count());
        Assert.Equal(new[] { "STORE|Monthly|18.99", "STORE|Monthly|5.00" }, keys.Select(k => k.Key));
    }

    [Fact]
    public async Task TheEndpoints_NeedASignedInUser()
    {
        await using var finance = Finance();
        await using var factory = new HestiaApiFactory(TestHost.Settings(finance.HostSettings()), signedIn: false);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Api)).StatusCode);
    }

    private static FakeFinance Finance()
    {
        var gym = FinanceData.Payment("GYM", Utc(2026, 8, 20));
        gym.PriceChange = null;
        gym.Amount = 50m;
        gym.MonthlyCost = 50m;
        gym.YearlyCost = 600m;
        return new FakeFinance
        {
            Recurring = new RecurringReport
            {
                Payments =
                [
                    gym,
                    FinanceData.Payment("NETFLIX.COM", Utc(2026, 8, 20)),
                    FinanceData.Payment("OLD BOX", Utc(2025, 12, 20), RecurringStatus.Stopped)
                ]
            }
        };
    }

    private static HestiaApiFactory Host(FakeFinance finance) =>
        new(TestHost.Settings(finance.HostSettings()), TestHost.WithClock(new TestClock(Now)));

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static async Task<SubscriptionListDto> ListAsync(HttpClient client)
    {
        var response = await client.GetAsync(Api);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<SubscriptionListDto>();
    }

    private static async Task<SubscriptionDto> PutAsync(HttpClient client, string id, SubscriptionRequest request)
    {
        var response = await client.PutAsJsonAsync($"{Api}/{id}", request, HestiaApiFactory.Json);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<SubscriptionDto>();
    }

    private static async Task<IReadOnlyList<AlertDto>> AlertsAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/alerts?refresh=true")).ReadAsync<AlertList>()).Alerts.Where(a => a.Module == "Subscriptions").ToList();
}
