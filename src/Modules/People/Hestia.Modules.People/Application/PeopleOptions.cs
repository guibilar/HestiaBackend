namespace Hestia.Modules.People.Application;

/// <summary>The settings of the People module (section <c>People</c>).</summary>
public sealed class PeopleOptions
{
    public const string SectionName = "People";

    /// <summary>A birthday today or in the next days (7) is an alert ("Needs attention").</summary>
    public int BirthdayAlertDays { get; set; } = 7;

    /// <summary>The summary lists the birthdays today and in the next days (30).</summary>
    public int UpcomingDays { get; set; } = 30;

    /// <summary>True when the settings can work. The host checks this at start.</summary>
    public bool IsValid() => BirthdayAlertDays is >= 0 and <= 366 && UpcomingDays is >= 0 and <= 366;

    public const string ValidationMessage =
        "People: set People:BirthdayAlertDays and People:UpcomingDays from 0 to 366.";
}
