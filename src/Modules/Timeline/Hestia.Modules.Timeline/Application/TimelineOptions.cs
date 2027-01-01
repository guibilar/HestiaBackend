namespace Hestia.Modules.Timeline.Application;

/// <summary>The settings of the Timeline module (section <c>Timeline</c>).</summary>
public sealed class TimelineOptions
{
    public const string SectionName = "Timeline";

    /// <summary>The most days that one page can have.</summary>
    public const int MaxDays = 31;

    /// <summary>How long the Timeline waits for one module's source.</summary>
    public TimeSpan SourceTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public bool IsValid() => SourceTimeout > TimeSpan.Zero;

    public const string ValidationMessage =
        "Timeline: set Timeline:SourceTimeout to more than zero.";
}
