using Hestia.Platform.Hosting;

namespace Hestia.Modules.Finance.Application.Reports;

/// <summary>
/// "Today" and "this month" in the time zone of the host (<see cref="HestiaDays"/>). Transactions are stored as calendar dates at midnight UTC, so results are expressed the same way.
/// </summary>
public class ReportingCalendar(HestiaDays days)
{
    public DateTime Today() => days.Today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public DateTime CurrentMonthStart()
    {
        var today = Today();
        return new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
    }
}
