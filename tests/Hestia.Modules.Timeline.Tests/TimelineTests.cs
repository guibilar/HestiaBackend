using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Timeline.Contracts;
using Hestia.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Timeline.Tests;

/// <summary>
/// T16: the Timeline merges the entries of every module, day by day, newest first, from their own data. Money's come
/// from finance (transactions, and the month review of T82). The host's clock is noon in Toronto on Saturday,
/// October 10th, 2026.
/// </summary>
public class TimelineTests
{
    private const string TimeZone = "America/Toronto";
    private static readonly DateTimeOffset Noon = new(2026, 10, 10, 16, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 10, 10);

    private sealed class Host : IAsyncDisposable
    {
        public required HestiaApiFactory Factory { get; init; }
        public required TestClock Clock { get; init; }
        public required FakeFinance Finance { get; init; }
        public HttpClient Client => _client ??= Factory.CreateClient();
        private HttpClient? _client;

        public async Task<TimelineDto> TimelineAsync(string query = "")
        {
            var response = await Client.GetAsync($"/api/timeline{query}");
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return await response.ReadAsync<TimelineDto>();
        }

        public async Task<T> PostAsync<T>(string url, object body)
        {
            var response = await Client.PostAsJsonAsync(url, body, HestiaApiFactory.Json);
            Assert.True(response.IsSuccessStatusCode, $"{url}: {await response.Content.ReadAsStringAsync()}");
            return await response.ReadAsync<T>();
        }

        public async ValueTask DisposeAsync()
        {
            _client?.Dispose();
            await Factory.DisposeAsync();
            await Finance.DisposeAsync();
        }
    }

    private sealed record Created(Guid Id);

    private sealed record CreatedPerson(Created Person);

    private static Host Start(Action<FakeFinance>? finance = null)
    {
        var fake = new FakeFinance
        {
            Transactions =
            [
                FinanceData.Transaction(Guid.Parse("0199b0b0-0000-7000-8000-000000000001"), FinanceData.Utc(2026, 10, 10), "COSTCO", -142.18m, "Groceries", "CIBC Visa"),
                FinanceData.Transaction(Guid.Parse("0199b0b0-0000-7000-8000-000000000002"), FinanceData.Utc(2026, 10, 2), "PAYROLL", 2400m, "Salary", "CIBC Visa")
            ],
            Review = new ReviewReport { Spending = 1234.5m, Purchases = 41, NoSpendDays = 6 }
        };
        finance?.Invoke(fake);
        var clock = new TestClock(Noon);
        var settings = fake.HostSettings(new Dictionary<string, string?>
        {
            ["Hestia:TimeZone"] = TimeZone,
            ["Documents:Ocr:Enabled"] = "false"
        });
        var factory = new HestiaApiFactory(settings, services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
        return new Host { Factory = factory, Clock = clock, Finance = fake };
    }

    private static async Task SeedAsync(Host host)
    {
        // Yesterday evening in Toronto: a person, a contact, a document, an item, and a task done.
        host.Clock.Now = new DateTimeOffset(2026, 10, 10, 2, 30, 0, TimeSpan.Zero); // Oct 9, 22:30 in Toronto
        var person = await host.PostAsync<CreatedPerson>("/api/people", new { name = "Marco Silva", relationship = "Friend" });
        await host.PostAsync<Created>($"/api/people/{person.Person.Id}/interactions", new { kind = "Coffee", occurredOn = "2026-10-08", note = "New job" });
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Car insurance policy"), "title");
        form.Add(new StringContent("Insurance"), "kind");
        var file = new ByteArrayContent("%PDF-1.4\n%%EOF\n"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "files", "policy.pdf");
        var upload = await host.Client.PostAsync("/api/documents", form);
        Assert.True(upload.IsSuccessStatusCode, await upload.Content.ReadAsStringAsync());
        var room = await host.PostAsync<Created>("/api/home/rooms", new { name = "Kitchen" });
        await host.PostAsync<Created>("/api/home/items", new { name = "Dishwasher", roomId = room.Id });
        var task = await host.PostAsync<Created>("/api/tasks", new { title = "Change the furnace filter" });
        await host.PostAsync<Created>($"/api/tasks/{task.Id}/done", new { });

        // Today at noon: the journal entry.
        host.Clock.Now = Noon;
        var journal = await host.Client.PutAsJsonAsync("/api/journal/entries/2026-10-10", new { text = "Finished the handouts.\nLong walk." });
        Assert.True(journal.IsSuccessStatusCode, await journal.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheTimeline_MergesEveryModule_DayByDay_NewestFirst()
    {
        await using var host = Start();
        await SeedAsync(host);

        var timeline = await host.TimelineAsync();

        // Earlier: the next page ends on Oct 2 (PAYROLL), the latest day with an entry before this page.
        Assert.Equal((Today, new DateOnly(2026, 10, 4), Today, new DateOnly(2026, 10, 3), true),
            (timeline.Today, timeline.From, timeline.To, timeline.Earlier, timeline.HasEarlier));
        Assert.All(timeline.Modules, module => Assert.Equal(TimelineModuleStatus.Complete, module.Status));
        Assert.Equal(["Documents", "Home", "Journal", "Money", "People", "Tasks"], timeline.Modules.Select(m => m.Module));
        Assert.Equal([Today, new DateOnly(2026, 10, 9), new DateOnly(2026, 10, 8)], timeline.Days.Select(d => d.Day));

        // Today: the transaction and the journal entry (both for the whole day), by module.
        Assert.Equal(
            [("money.transaction.0199b0b0-0000-7000-8000-000000000001", "COSTCO", "Groceries · CIBC Visa", (decimal?)-142.18m),
             ("journal", "Journal", "Finished the handouts. Long walk.", null)],
            timeline.Days[0].Entries.Select(e => (e.Module == "Journal" ? "journal" : e.Id, e.Title, e.Text, e.Amount))
                .OrderBy(e => e.Item1 == "journal" ? 1 : 0));
        Assert.Contains(timeline.Days[0].Entries, e => e.Link == "/money/transactions?id=0199b0b0-0000-7000-8000-000000000001");

        // Yesterday evening in Toronto (after midnight UTC): the things added, the task done.
        var yesterday = timeline.Days[1].Entries;
        Assert.Equal(
            ["Added Marco Silva", "Car insurance policy", "Change the furnace filter", "Dishwasher"],
            yesterday.Select(e => e.Title).Order());
        Assert.All(yesterday, e => Assert.NotNull(e.At));
        Assert.Contains(yesterday, e => e is { Kind: "document-added", Text: "Insurance" } && e.Link!.StartsWith("/documents/"));
        Assert.Contains(yesterday, e => e is { Kind: "item-added", Text: "Added to Kitchen" });
        Assert.Contains(yesterday, e => e is { Kind: "task-done", Text: "Done" } && e.Link!.StartsWith("/tasks/"));

        var contact = Assert.Single(timeline.Days[2].Entries);
        Assert.Equal(("contact", "Coffee with Marco Silva", "New job", (DateTimeOffset?)null), (contact.Kind, contact.Title, contact.Text, contact.At));

        // Finance got the days of the page, as the signed-in user.
        var filter = host.Finance.Arguments<TransactionFilterDto>(FinanceQuery.FilterTransactions).Single(f => f.StartDate is not null);
        Assert.Equal((FinanceData.Utc(2026, 10, 4), FinanceData.Utc(2026, 10, 10)), (filter.StartDate, filter.EndDate));
    }

    [Fact]
    public async Task ThePreviousPage_EndsTheDayBeforeEarlier_AndHasTheMonthReview()
    {
        await using var host = Start();

        var page = await host.TimelineAsync("?before=2026-10-04&days=7");

        Assert.Equal((new DateOnly(2026, 9, 27), new DateOnly(2026, 10, 3)), (page.From, page.To));
        var october1 = Assert.Single(page.Days, d => d.Day == new DateOnly(2026, 10, 1));
        var review = Assert.Single(october1.Entries);
        Assert.Equal(("money.month-review.2026-09", "September in review", "41 purchases, 6 days without spending", (decimal?)-1234.5m,
            "/money/review?year=2026&month=9"), (review.Id, review.Title, review.Text, review.Amount, review.Link));
        Assert.Contains(new FinanceCall(FinanceQuery.GetReview, new ReviewPeriod(2026, 9)), host.Finance.Calls);
        // The transaction of Oct 2 is on this page; the one of today is not (finance gave it, but it is outside the days).
        Assert.Contains(page.Days.SelectMany(d => d.Entries), e => e.Title == "PAYROLL");
        Assert.DoesNotContain(page.Days.SelectMany(d => d.Entries), e => e.Title == "COSTCO");
    }

    [Fact]
    public async Task Earlier_SkipsTheDaysWithoutEntries()
    {
        await using var host = Start();

        // Oct 8 to 10: COSTCO. Before it, the latest entry is PAYROLL on Oct 2, so the next page ends on Oct 2.
        var page = await host.TimelineAsync("?days=3");

        Assert.Equal((new DateOnly(2026, 10, 8), new DateOnly(2026, 10, 3), true), (page.From, page.Earlier, page.HasEarlier));
        var next = await host.TimelineAsync($"?before={page.Earlier:yyyy-MM-dd}&days=3");
        Assert.Equal(new DateOnly(2026, 10, 2), next.Days[0].Day);
        Assert.Contains(next.Days[0].Entries, e => e.Title == "PAYROLL");
        // Finance was asked for the latest transaction before the page: one, up to the day before it.
        Assert.Contains(host.Finance.Arguments<TransactionFilterDto>(FinanceQuery.FilterTransactions),
            f => f.PageSize == 1 && f.EndDate == FinanceData.Utc(2026, 10, 7) && f.StartDate is null);
    }

    [Fact]
    public async Task NothingEarlier_HasEarlierIsFalse()
    {
        await using var host = Start();

        // Sep 29 to Oct 1 (the review of September). No module has anything before it.
        var page = await host.TimelineAsync("?before=2026-10-02&days=3");

        Assert.Equal((false, page.From), (page.HasEarlier, page.Earlier));
        Assert.Contains(page.Days.SelectMany(d => d.Entries), e => e.Kind == "month-review");
    }

    [Fact]
    public async Task ASourceThatFails_MayHaveMore_SoThereIsSomethingEarlier()
    {
        await using var host = Start(fake => fake.Failing[FinanceQuery.FilterTransactions] = true);

        var page = await host.TimelineAsync("?before=2026-10-02&days=3");

        // Finance did not answer: the Timeline cannot know, so "Show earlier" stays, with the days before this page.
        Assert.Equal((true, page.From), (page.HasEarlier, page.Earlier));
    }

    [Fact]
    public async Task AMonthWithoutPurchasesOrSpending_HasNoReview()
    {
        await using var host = Start(fake => fake.Review = new ReviewReport { NoSpendDays = 30 });

        var page = await host.TimelineAsync("?before=2026-10-04&days=7");

        Assert.DoesNotContain(page.Days.SelectMany(d => d.Entries), e => e.Kind == "month-review");
        Assert.Equal(TimelineModuleStatus.Complete, page.Modules.Single(m => m.Module == "Money").Status);
    }

    [Fact]
    public async Task EveryModule_SaysItsLatestDayBefore()
    {
        await using var host = Start(fake => fake.Transactions = []);
        await SeedAsync(host);

        // The seed is on Oct 8 (contact), Oct 9 (person, document, item, task) and Oct 10 (journal).
        foreach (var (module, before, latest) in new[]
                 {
                     ("People", "2026-10-11", new DateOnly(2026, 10, 9)), ("People", "2026-10-10", new DateOnly(2026, 10, 8)),
                     ("Documents", "2026-10-11", new DateOnly(2026, 10, 9)), ("Home", "2026-10-11", new DateOnly(2026, 10, 9)),
                     ("Tasks", "2026-10-11", new DateOnly(2026, 10, 9)),
                 })
        {
            var page = await host.TimelineAsync($"?module={module}&before={before}&days=1");
            Assert.Equal((module, true, latest.AddDays(1)), (module, page.HasEarlier, page.Earlier));
        }
        var journal = await host.TimelineAsync("?module=Journal&before=2026-10-10&days=1");
        Assert.False(journal.HasEarlier);
        var documents = await host.TimelineAsync("?module=Documents&before=2026-10-09&days=1");
        Assert.False(documents.HasEarlier);
    }

    [Fact]
    public async Task TheGicsWithoutACashAccount_HaveTheirPurchaseAndPayments_AndSayTheirLatestDay()
    {
        static GicOutputDto Gic(string issuer, DateOnly start, Guid? cashAccountId = null, GicKind kind = GicKind.Gic, DateOnly? cashedOn = null,
            Guid? renewedFromId = null) => new()
            {
                Id = Guid.NewGuid(), Issuer = issuer, AccountName = "Brokerage", Kind = kind, Rate = 4.5m, Principal = 5_000m, StartDate = start,
                MaturityDate = start.AddYears(1), CashedOn = cashedOn, CashAccountId = cashAccountId, RenewedFromId = renewedFromId,
            };
        static GicEvent Payment(GicOutputDto gic, DateOnly date, GicEventKind kind, decimal amount) => new()
        {
            GicId = gic.Id, Issuer = gic.Issuer, AccountName = gic.AccountName, Date = date, Kind = kind, Amount = amount,
        };
        var bought = Gic("EQ Bank", new DateOnly(2026, 10, 5));
        var renewal = Gic("Oaken", new DateOnly(2026, 10, 6), kind: GicKind.TermDeposit, renewedFromId: Guid.NewGuid());
        var bond = Gic("Canada", new DateOnly(2025, 9, 1), kind: GicKind.Bond, cashedOn: new DateOnly(2026, 10, 9));
        var monthly = Gic("Home Trust", new DateOnly(2026, 6, 8));
        // A GIC with a cash account has its rows in the transactions: no entries of its own.
        var withCash = Gic("Tangerine", new DateOnly(2026, 10, 7), cashAccountId: Guid.NewGuid());
        await using var host = Start(fake =>
        {
            fake.Transactions = [];
            fake.Gics = [bought, renewal, bond, monthly, withCash];
            fake.GicEvents =
            [
                Payment(monthly, new DateOnly(2026, 9, 8), GicEventKind.InterestPayment, 18.75m),
                Payment(monthly, new DateOnly(2026, 10, 8), GicEventKind.InterestPayment, 18.75m),
                Payment(bond, new DateOnly(2026, 10, 9), GicEventKind.Maturity, 5_250m),
                Payment(withCash, new DateOnly(2026, 10, 8), GicEventKind.InterestPayment, 20m),
            ];
        });

        var page = await host.TimelineAsync("?module=money&days=7");

        Assert.Equal(
            [
                ("money.gic-maturity." + bond.Id.ToString("D") + ".20261009", "gic-maturity", "Bond cashed early · Canada", "Brokerage", 5_250m),
                ("money.gic-interest." + monthly.Id.ToString("D") + ".20261008", "gic-interest", "GIC interest · Home Trust", "Brokerage", 18.75m),
                ("money.gic-purchase." + renewal.Id.ToString("D"), "gic-purchase", "Renewed a term deposit · Oaken", "4.5% · Brokerage", -5_000m),
                ("money.gic-purchase." + bought.Id.ToString("D"), "gic-purchase", "Bought a GIC · EQ Bank", "4.5% · Brokerage", -5_000m),
            ],
            page.Days.SelectMany(d => d.Entries).Select(e => (e.Id, e.Kind, e.Title, e.Text, e.Amount!.Value)));
        Assert.Equal($"/money/investments?gic={bought.Id:D}", page.Days.SelectMany(d => d.Entries).Last().Link);
        Assert.Equal(TimelineModuleStatus.Complete, Assert.Single(page.Modules).Status);

        // Before the page: the review of September, on Oct 1. Before Sep 24: the interest of Sep 8.
        Assert.Equal((true, new DateOnly(2026, 10, 2)), (page.HasEarlier, page.Earlier));
        var september = await host.TimelineAsync("?module=money&before=2026-10-01&days=7");
        Assert.Equal((true, new DateOnly(2026, 9, 9)), (september.HasEarlier, september.Earlier));
    }

    [Fact]
    public async Task TheGicsThatDoNotLoad_MakeMoneyPartial()
    {
        await using var host = Start(fake => fake.Failing[FinanceQuery.GetGics] = true);

        var page = await host.TimelineAsync("?module=money&days=7");

        Assert.Equal(TimelineModuleStatus.Partial, Assert.Single(page.Modules).Status);
        Assert.Contains(page.Days.SelectMany(d => d.Entries), e => e.Title == "COSTCO");
    }

    [Fact]
    public async Task OneModule_AndAPageAfterToday_EndsToday()
    {
        await using var host = Start();
        await SeedAsync(host);

        var money = await host.TimelineAsync("?module=money&before=2026-12-01&days=3");

        Assert.Equal((new DateOnly(2026, 10, 8), Today), (money.From, money.To));
        Assert.Equal(["Money"], money.Modules.Select(m => m.Module));
        Assert.All(money.Days.SelectMany(d => d.Entries), e => Assert.Equal("Money", e.Module));
    }

    [Fact]
    public async Task FinanceDown_FailsMoneyOnly()
    {
        await using var host = Start(fake => fake.Failing[FinanceQuery.FilterTransactions] = true);
        await SeedAsync(host);

        var timeline = await host.TimelineAsync();

        Assert.Equal(TimelineModuleStatus.Failed, timeline.Modules.Single(m => m.Module == "Money").Status);
        Assert.All(timeline.Modules.Where(m => m.Module != "Money"), m => Assert.Equal(TimelineModuleStatus.Complete, m.Status));
        Assert.DoesNotContain(timeline.Days.SelectMany(d => d.Entries), e => e.Module == "Money");
        Assert.Contains(timeline.Days.SelectMany(d => d.Entries), e => e.Module == "Journal");
    }

    [Fact]
    public async Task AReviewThatDoesNotLoad_MakesMoneyPartial()
    {
        await using var host = Start(fake => fake.Failing[FinanceQuery.GetReview] = true);

        var page = await host.TimelineAsync("?before=2026-10-04");

        Assert.Equal(TimelineModuleStatus.Partial, page.Modules.Single(m => m.Module == "Money").Status);
        Assert.Contains(page.Days.SelectMany(d => d.Entries), e => e.Title == "PAYROLL");
    }

    [Theory]
    [InlineData("?days=0")]
    [InlineData("?days=32")]
    [InlineData("?module=Recipes")]
    // Year 1: the page would start before 0001-01-01 (it was a 500).
    [InlineData("?before=0001-01-01")]
    [InlineData("?before=0001-01-05&days=7")]
    public async Task BadParameters_Are400(string query)
    {
        await using var host = Start();

        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.GetAsync($"/api/timeline{query}")).StatusCode);
    }

    [Fact]
    public async Task AReadOnlyUser_ReadsTheTimeline()
    {
        await using var host = Start();
        host.Client.DefaultRequestHeaders.Add(TestSignIn.ReadOnlyHeader, "yes");

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/timeline")).StatusCode);
    }

    [Fact]
    public void TheRange_GivesUtcMoments_AndLocalDays()
    {
        var range = new TimelineRange(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), TimeZoneInfo.FindSystemTimeZoneById(TimeZone));

        // Nov 1, 2026 is the end of daylight time in Toronto: the day has 25 hours.
        Assert.Equal((new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 2, 5, 0, 0, TimeSpan.Zero)),
            (range.Start, range.End));
        Assert.Equal(TimeSpan.Zero, range.Start.Offset);
        Assert.Equal(new DateOnly(2026, 10, 31), range.DayOf(new DateTimeOffset(2026, 11, 1, 3, 59, 0, TimeSpan.Zero)));
    }
}
