using Microsoft.Extensions.Configuration;

namespace Hestia.Platform.Hosting;

/// <summary>
/// The clock of the host and the one time zone that decides which day it is, for all modules (T85):
/// <c>Hestia:TimeZone</c> (IANA, for example America/Edmonton; Docker: <c>TZ</c>).
/// </summary>
public sealed class HestiaDays(TimeProvider time, IConfiguration configuration)
{
    public const string SettingKey = "Hestia:TimeZone";

    /// <summary>The zone when nothing is set.</summary>
    public const string DefaultTimeZone = "UTC";

    public TimeZoneInfo TimeZone { get; } = ZoneOf(configuration);

    public DateTimeOffset Now => time.GetUtcNow();

    public DateOnly Today => DayOf(Now);

    /// <summary>The local day of a moment.</summary>
    public DateOnly DayOf(DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, TimeZone).DateTime);

    /// <summary>The zone in <c>Hestia:TimeZone</c>, else <see cref="DefaultTimeZone"/>.</summary>
    /// <exception cref="InvalidOperationException">The setting is not a time zone. The host does not start.</exception>
    private static TimeZoneInfo ZoneOf(IConfiguration configuration)
    {
        var id = configuration[SettingKey] is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : DefaultTimeZone;
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)
            ? zone
            : throw new InvalidOperationException(
                $"{SettingKey} is \"{id}\", which is not a time zone. Set it to an IANA time zone, for example America/Edmonton.");
    }
}
