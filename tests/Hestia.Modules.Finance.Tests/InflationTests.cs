using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Contracts;
using Hestia.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Finance.Tests;

/// <summary>The CPI of Canada (from the Bank of Canada, or entered by hand) and the real returns of the GICs.</summary>
public class InflationTests
{
    private const string Inflation = "/api/Inflation";
    private const string Returns = "/api/Reports/gic-returns";

    /// <summary>A source that answers with its months, or fails.</summary>
    private sealed class FakeSource : IInflationSource
    {
        public List<(DateOnly Month, decimal Value)> Months { get; } = [];
        public string? Failure { get; set; }
        /// <summary>How many reads fail before the source answers.</summary>
        public int FailuresLeft { get; set; }
        public int Reads { get; private set; }
        public DateOnly? AskedFrom { get; private set; }

        public string Name => "Bank of Canada";
        public string Series => "V41690973";

        public Task<IReadOnlyList<(DateOnly Month, decimal Value)>> GetMonthsAsync(DateOnly from, CancellationToken cancellationToken = default)
        {
            AskedFrom = from;
            Reads++;
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                throw new InflationSourceException("The Bank of Canada did not answer.");
            }
            return Failure is { } failure
                ? throw new InflationSourceException(failure)
                : Task.FromResult<IReadOnlyList<(DateOnly, decimal)>>(Months.Where(m => m.Month >= from).ToList());
        }
    }

    private static (FinanceApiFactory Factory, FakeSource Source) FactoryOnOctober15()
    {
        var source = new FakeSource();
        var factory = new FinanceApiFactory(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(DateTimeOffset.Parse("2026-10-15T16:00:00Z"))));
            services.RemoveAll<IInflationSource>();
            services.AddSingleton<IInflationSource>(source);
        });
        return (factory, source);
    }

    private static DateOnly Month(int year, int month) => new(year, month, 1);

    [Fact]
    public async Task TheHost_ReadsTheBankByItself_AndAgainSoonAfterAFailure()
    {
        var source = new FakeSource { FailuresLeft = 2 };
        source.Months.Add((Month(2026, 9), 168.1m));
        await using var factory = new FinanceApiFactory(
            services =>
            {
                services.RemoveAll<IInflationSource>();
                services.AddSingleton<IInflationSource>(source);
            },
            settings: new Dictionary<string, string?>
            {
                ["Finance:Inflation:Enabled"] = "true",
                ["Finance:Inflation:FirstDelay"] = "00:00:00",
                ["Finance:Inflation:RetryDelay"] = "00:00:00.100",
                ["Finance:Inflation:Interval"] = "01:00:00",
            });
        var client = factory.CreateClient();

        var report = await Wait.UntilAsync(async () => await (await client.GetAsync(Inflation)).ReadAsync<InflationReport>(),
            r => r.Months.Count == 1);

        Assert.Single(report.Months);
        Assert.Null(report.LastError);
        // Two failed reads, then the one that worked; the next one is an hour later.
        await Task.Delay(300);
        Assert.Equal(3, source.Reads);
    }

    [Fact]
    public async Task TheHost_DoesNotReadTheBank_WhenTheReadIsOff()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();

        await client.GetAsync(Inflation);
        await Task.Delay(300);

        Assert.Equal(0, source.Reads);
    }

    private static async Task<InflationReport> RefreshAsync(HttpClient client)
    {
        var response = await client.PostAsync($"{Inflation}/refresh", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsync<InflationReport>();
    }

    private static async Task<Guid> HoldingAccountAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/Accounts",
            new { name = "Brokerage", type = AccountType.Investment, format = StatementFormat.Manual }, FinanceApiFactory.Json);
        return (await response.ReadAsync<AccountOutputDto>()).Id;
    }

    private static async Task<GicOutputDto> AddGicAsync(HttpClient client, Guid account, decimal principal, decimal rate, string start,
        string maturity, GicInterest interest = GicInterest.CompoundAnnually, string issuer = "EQ Bank")
    {
        var response = await client.PostAsJsonAsync("/api/Gics",
            new { accountId = account, issuer, principal, rate, startDate = start, maturityDate = maturity, interest }, FinanceApiFactory.Json);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<GicOutputDto>();
    }

    [Fact]
    public async Task ARefresh_StoresTheMonthsOfTheBank_WithTheInflationOf12Months()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();
        source.Months.AddRange([(Month(2025, 9), 164.0m), (Month(2026, 8), 167.5m), (Month(2026, 9), 168.1m)]);

        var empty = await (await client.GetAsync(Inflation)).ReadAsync<InflationReport>();
        var report = await RefreshAsync(client);

        Assert.Empty(empty.Months);
        Assert.Null(empty.LastRefresh);
        Assert.Equal((new DateOnly(1995, 1, 1), "Bank of Canada", "V41690973"), (source.AskedFrom!.Value, report.Source, report.Series));
        Assert.Equal(Month(2026, 9), report.LastMonth);
        // 168.1 / 164.0 - 1 = 2.5%.
        Assert.Equal(2.5m, report.AnnualRate);
        Assert.Equal(DateTimeOffset.Parse("2026-10-15T16:00:00Z"), report.LastRefresh);
        Assert.Null(report.LastError);
        Assert.Equal(
            [(Month(2026, 9), 168.1m, false, (decimal?)2.5m), (Month(2026, 8), 167.5m, false, null), (Month(2025, 9), 164.0m, false, null)],
            report.Months.Select(m => (m.Month, m.Value, m.Manual, m.AnnualRate)));

        // A second read changes nothing.
        Assert.Equal(3, (await RefreshAsync(client)).Months.Count);
    }

    [Fact]
    public async Task AFailedRefresh_KeepsTheMonths_AndSaysWhy()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();
        source.Months.Add((Month(2026, 9), 168.1m));
        await RefreshAsync(client);

        source.Failure = "The Bank of Canada did not answer.";
        var failed = await RefreshAsync(client);

        Assert.Equal("The Bank of Canada did not answer.", failed.LastError);
        Assert.Equal(DateTimeOffset.Parse("2026-10-15T16:00:00Z"), failed.LastRefresh);
        Assert.Single(failed.Months);

        source.Failure = null;
        Assert.Null((await RefreshAsync(client)).LastError);
    }

    [Fact]
    public async Task AMonthEnteredByHand_FillsAGap_UntilTheBankPublishesIt()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();
        source.Months.Add((Month(2026, 9), 168.1m));
        await RefreshAsync(client);

        // Any day of the month names the month.
        var entered = await client.PutAsJsonAsync($"{Inflation}/2026-10-20", new { value = 168.4m }, FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.OK, entered.StatusCode);
        Assert.Equal((Month(2026, 10), 168.4m, true), Tuple(await entered.ReadAsync<PriceIndexMonth>()));
        var changed = await client.PutAsJsonAsync($"{Inflation}/2026-10-01", new { value = 168.6m }, FinanceApiFactory.Json);
        Assert.Equal(168.6m, (await changed.ReadAsync<PriceIndexMonth>()).Value);
        Assert.Equal(Month(2026, 10), (await (await client.GetAsync(Inflation)).ReadAsync<InflationReport>()).LastMonth);

        // The month of the bank cannot be changed or deleted.
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PutAsJsonAsync($"{Inflation}/2026-09-01", new { value = 1m }, FinanceApiFactory.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"{Inflation}/2026-09-01")).StatusCode);

        // The bank publishes October: its value replaces the one entered.
        source.Months.Add((Month(2026, 10), 168.5m));
        var report = await RefreshAsync(client);
        Assert.Equal((Month(2026, 10), 168.5m, false), Tuple(report.Months[0]));
        Assert.Equal(2, report.Months.Count);
    }

    [Fact]
    public async Task AMonthEnteredByHand_CanBeDeleted()
    {
        var (factory, _) = FactoryOnOctober15();
        await using var __ = factory;
        var client = factory.CreateClient();
        await client.PutAsJsonAsync($"{Inflation}/1990-01-01", new { value = 78.4m }, FinanceApiFactory.Json);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Inflation}/1990-01-15")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Inflation}/1990-01-01")).StatusCode);
        Assert.Empty((await (await client.GetAsync(Inflation)).ReadAsync<InflationReport>()).Months);
    }

    [Theory]
    [InlineData("2026-11-01")]
    [InlineData("1899-12-01")]
    public async Task AMonthAfterThisMonth_OrBefore1900_IsRefused(string month)
    {
        var (factory, _) = FactoryOnOctober15();
        await using var __ = factory;
        var client = factory.CreateClient();

        var response = await client.PutAsJsonAsync($"{Inflation}/{month}", new { value = 170m }, FinanceApiFactory.Json);

        await TestHost.AssertBadRequestAsync(response, "month");
    }

    [Fact]
    public async Task AMonthAheadOfTheBank_CountsForTheMonthsBetween()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();
        var account = await HoldingAccountAsync(client);
        // Paid monthly: a payment on August 15th, a month that has no value of its own.
        await AddGicAsync(client, account, 10_000m, 4m, "2026-06-15", "2027-06-15", GicInterest.PaidMonthly);
        source.Months.Add((Month(2026, 6), 100m));
        await RefreshAsync(client);
        await client.PutAsJsonAsync($"{Inflation}/2026-09-01", new { value = 101m }, FinanceApiFactory.Json);

        var line = Assert.Single((await (await client.GetAsync(Returns)).ReadAsync<GicReturnsReport>()).Gics);

        Assert.NotNull(line.Real);
        Assert.True(line.Real < line.Nominal);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"value\":0}")]
    [InlineData("{\"value\":10001}")]
    public async Task AValueOutsideTheRange_IsRefused(string body)
    {
        var (factory, _) = FactoryOnOctober15();
        await using var __ = factory;
        var client = factory.CreateClient();

        var response = await client.PutAsync($"{Inflation}/2026-10-01", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        await TestHost.AssertBadRequestAsync(response, "Value");
    }

    [Fact]
    public async Task TheReturns_OfAGicThatMatured_AreItsRateBeforeAndAfterInflation()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();
        var account = await HoldingAccountAsync(client);
        // 730 days at 5% compounded each year: 11,025. Prices also grew 5% a year: 100 to 110.25.
        var gic = await AddGicAsync(client, account, 10_000m, 5m, "2021-01-15", "2023-01-15");
        source.Months.AddRange([(Month(2021, 1), 100m), (Month(2023, 1), 110.25m), (Month(2026, 9), 130m)]);
        await RefreshAsync(client);

        var report = await (await client.GetAsync(Returns)).ReadAsync<GicReturnsReport>();

        Assert.Equal((new DateOnly(2026, 10, 15), Month(2026, 9)), (report.AsOf, report.InflationTo));
        var line = Assert.Single(report.Gics);
        Assert.Equal((gic.Id, "EQ Bank", "Brokerage", GicStatus.Matured, 10_000m), (line.GicId, line.Issuer, line.AccountName, line.Status, line.Principal));
        Assert.Equal((new DateOnly(2021, 1, 15), new DateOnly(2023, 1, 15)), (line.From, line.To));
        Assert.Equal((5.00m, (decimal?)5.00m, (decimal?)0.00m), (line.Nominal, line.Inflation, line.Real));
        Assert.Equal((line.Nominal, line.Inflation, line.Real), (report.Total!.Nominal, report.Total.Inflation, report.Total.Real));
    }

    [Fact]
    public async Task AnActiveGic_EndsToday_WithTheLastCpiValueForTheMonthsAfterIt()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();
        var account = await HoldingAccountAsync(client);
        // From 2025-10-15 to today: 365 days, so the value of today is 10,400 at 4% simple interest.
        await AddGicAsync(client, account, 10_000m, 4m, "2025-10-15", "2027-10-15", GicInterest.Simple);
        // October 2026 is not published yet: September counts for it. 102 / 100: 2% inflation.
        source.Months.AddRange([(Month(2025, 10), 100m), (Month(2026, 9), 102m)]);
        await RefreshAsync(client);

        var line = Assert.Single((await (await client.GetAsync(Returns)).ReadAsync<GicReturnsReport>()).Gics);

        Assert.Equal((GicStatus.Active, new DateOnly(2026, 10, 15)), (line.Status, line.To));
        // Real: 1.04 / 1.02 - 1 = 1.96%.
        Assert.Equal((4.00m, (decimal?)2.00m, (decimal?)1.96m), (line.Nominal, line.Inflation, line.Real));
    }

    [Fact]
    public async Task WithoutTheCpiOfItsMonths_AGicHasOnlyItsNominalReturn()
    {
        var (factory, source) = FactoryOnOctober15();
        await using var _ = factory;
        var client = factory.CreateClient();
        var account = await HoldingAccountAsync(client);
        await AddGicAsync(client, account, 10_000m, 5m, "2021-01-15", "2023-01-15");

        var none = await (await client.GetAsync(Returns)).ReadAsync<GicReturnsReport>();
        // The CPI starts after the GIC.
        source.Months.Add((Month(2022, 1), 100m));
        await RefreshAsync(client);
        var late = Assert.Single((await (await client.GetAsync(Returns)).ReadAsync<GicReturnsReport>()).Gics);

        Assert.Null(none.InflationTo);
        Assert.Equal((5.00m, (decimal?)null, (decimal?)null), (none.Gics[0].Nominal, none.Gics[0].Inflation, none.Gics[0].Real));
        Assert.Equal((5.00m, (decimal?)null, (decimal?)null), (late.Nominal, late.Inflation, late.Real));
    }

    [Fact]
    public async Task TheTotal_CountsAllGicsThatAreBought_AndARenewalCarriesTheMoneyOn()
    {
        var (factory, _) = FactoryOnOctober15();
        await using var __ = factory;
        var client = factory.CreateClient();
        var account = await HoldingAccountAsync(client);
        // 2024-10-15 to 2025-10-15: 365 days at 5%, then renewed at 5% with the 10,500.
        var first = await AddGicAsync(client, account, 10_000m, 5m, "2024-10-15", "2025-10-15");
        var renewal = await client.PostAsJsonAsync($"/api/Gics/{first.Id}/renew",
            new { accountId = account, issuer = "EQ Bank", principal = 10_500m, rate = 5m, startDate = "2025-10-15", maturityDate = "2026-10-15", interest = GicInterest.Simple },
            FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.Created, renewal.StatusCode);
        // Not bought yet: not in the returns.
        await AddGicAsync(client, account, 5_000m, 3m, "2026-11-01", "2027-11-01");
        // Started today: a return needs more than one day.
        await AddGicAsync(client, account, 5_000m, 3m, "2026-10-15", "2027-10-15", issuer: "Today Bank");

        var report = await (await client.GetAsync(Returns)).ReadAsync<GicReturnsReport>();

        Assert.Equal(3, report.Gics.Count);
        Assert.Null(report.Gics.Single(g => g.Issuer == "Today Bank").Nominal);
        // 10,000 on 2024-10-15, then 10,500 + 525 today (the renewal is a day from maturity) and 5,000 in and out today.
        Assert.Equal(new DateOnly(2024, 10, 15), report.Total!.From);
        Assert.InRange(report.Total.Nominal!.Value, 4.9m, 5.1m);
        Assert.Null(report.Total.Real);
    }

    private static (DateOnly, decimal, bool) Tuple(PriceIndexMonth month) => (month.Month, month.Value, month.Manual);
}
