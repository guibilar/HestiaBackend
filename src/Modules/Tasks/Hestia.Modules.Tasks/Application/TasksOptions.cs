namespace Hestia.Modules.Tasks.Application;

/// <summary>The settings of the Tasks module (section <c>Tasks</c>).</summary>
public sealed class TasksOptions
{
    public const string SectionName = "Tasks";

    /// <summary>The days after today that "upcoming" covers (the list filter and the summary).</summary>
    public int UpcomingDays { get; set; } = 7;

    /// <summary>
    /// The most overdue tasks with an alert each. With more overdue tasks, one alert (<c>tasks.overdue-many</c>) takes
    /// their place, so the "Needs attention" list stays short.
    /// </summary>
    public int MaxOverdueAlerts { get; set; } = 5;

    /// <summary>True when the settings can work. The host checks this at start.</summary>
    public bool IsValid() => UpcomingDays is >= 1 and <= 366 && MaxOverdueAlerts >= 1;

    public const string ValidationMessage =
        "Tasks: set Tasks:UpcomingDays from 1 to 366, and Tasks:MaxOverdueAlerts to 1 or more.";
}
