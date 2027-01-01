namespace Hestia.Modules.Home.Application;

/// <summary>The settings of the Home module (section <c>Home</c>).</summary>
public sealed class HomeOptions
{
    public const string SectionName = "Home";

    /// <summary>
    /// A warranty "ends soon" when its last day is today or in the next days (30): the alerts, the summary, and the
    /// filter <c>warranty=expiring</c>.
    /// </summary>
    public int WarrantySoonDays { get; set; } = 30;

    /// <summary>The last day of "ends soon", seen on <paramref name="today"/>.</summary>
    public DateOnly SoonUntil(DateOnly today) => today.AddDays(WarrantySoonDays);

    /// <summary>True when the settings can work. The host checks this at start.</summary>
    public bool IsValid() => WarrantySoonDays is >= 0 and <= 366;

    public const string ValidationMessage =
        "Home: set Home:WarrantySoonDays from 0 to 366.";
}
