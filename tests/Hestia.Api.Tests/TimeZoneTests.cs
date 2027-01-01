using Hestia.Platform.Hosting;
using Hestia.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hestia.Api.Tests;

/// <summary>T85: one time zone for all modules (<c>Hestia:TimeZone</c>).</summary>
public class TimeZoneTests
{
    [Fact]
    public async Task TheHost_UsesTheZoneOfTheSetting_AndLogsIt()
    {
        var logs = new LogCapture();
        // 03:00 UTC on October 1st is still September 30th in Edmonton.
        await using var factory = new HestiaApiFactory(new Dictionary<string, string?> { ["Hestia:TimeZone"] = "America/Edmonton" },
            services =>
            {
                services.AddSingleton<ILoggerProvider>(logs);
                services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(2026, 10, 1, 3, 0, 0, TimeSpan.Zero)));
            });
        factory.CreateClient();

        var days = factory.Services.GetRequiredService<HestiaDays>();
        Assert.Equal("America/Edmonton", days.TimeZone.Id);
        Assert.Equal(new DateOnly(2026, 9, 30), days.Today);
        Assert.Equal(new DateOnly(2026, 10, 1), days.DayOf(new DateTimeOffset(2026, 10, 1, 7, 0, 0, TimeSpan.Zero)));
        Assert.Single(logs.Find("Time zone: America/Edmonton", LogLevel.Information));
    }

    [Fact]
    public async Task WithoutAValue_TheZoneIsUtc()
    {
        await using var factory = new HestiaApiFactory(new Dictionary<string, string?> { ["Hestia:TimeZone"] = " " });
        factory.CreateClient();

        Assert.Equal("UTC", factory.Services.GetRequiredService<HestiaDays>().TimeZone.Id);
    }

    [Fact]
    public async Task AnUnknownTimeZone_StopsTheHost()
    {
        await using var factory = new HestiaApiFactory(new Dictionary<string, string?> { ["Hestia:TimeZone"] = "Mars/Olympus" });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Hestia:TimeZone is \"Mars/Olympus\"", error.ToString());
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
