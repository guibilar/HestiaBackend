using Hestia.Modules.Tasks.Contracts;
using Hestia.Platform.Exceptions;
using Hestia.Platform.Text;

namespace Hestia.Modules.Tasks.Domain;

/// <summary>The details of a task that the user sets: checked and cleaned for a create and for a change.</summary>
public sealed record TaskDetails(
    string Title,
    string? Notes,
    DateOnly? DueOn,
    List<string> Tags,
    TaskRepeatDto? Repeat,
    int? SortOrder)
{
    /// <summary>The tags, cleaned (<see cref="TagText.Normalize"/>).</summary>
    public static List<string> CleanTags(IEnumerable<string?>? tags) => TagText.Normalize(tags, "A task can have");

    /// <summary>The most units in one repeat step (for example 1000 days).</summary>
    public const int MaxEvery = 1000;

    /// <exception cref="InvalidInputException">A value cannot be used.</exception>
    /// <param name="title">The title.</param>
    /// <param name="notes">The notes.</param>
    /// <param name="dueOn">The due date. A repeated task without one is due on <paramref name="today"/>.</param>
    /// <param name="tags">The tags.</param>
    /// <param name="repeat">The repeat, or null.</param>
    /// <param name="sortOrder">The manual order, or null.</param>
    /// <param name="today">Today, in the time zone of the host.</param>
    public static TaskDetails Create(string? title, string? notes, DateOnly? dueOn, IEnumerable<string?>? tags,
        TaskRepeatRequest? repeat, int? sortOrder, DateOnly today)
    {
        var cleanTitle = title?.Trim() ?? string.Empty;
        if (cleanTitle.Length == 0)
        {
            throw new InvalidInputException("title", "Enter a title.");
        }
        if (cleanTitle.Length > TaskItem.MaxTitleLength)
        {
            throw new InvalidInputException("title", $"The title can have at most {TaskItem.MaxTitleLength} characters.");
        }
        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (cleanNotes?.Length > TaskItem.MaxNotesLength)
        {
            throw new InvalidInputException("notes", $"The notes can have at most {TaskItem.MaxNotesLength} characters.");
        }
        var cleanRepeat = ParseRepeat(repeat);
        // A repeated task has a due date: without one, the schedule starts today.
        var due = cleanRepeat is null ? dueOn : dueOn ?? today;
        return new TaskDetails(cleanTitle, cleanNotes, due, CleanTags(tags), cleanRepeat, sortOrder);
    }

    /// <exception cref="InvalidInputException">The repeat cannot be used.</exception>
    public static TaskRepeatDto? ParseRepeat(TaskRepeatRequest? repeat)
    {
        if (repeat is null)
        {
            return null;
        }
        if (repeat.Every is not { } every || every < 1 || every > MaxEvery)
        {
            throw new InvalidInputException("repeat.every", $"Repeat every 1 to {MaxEvery} units.");
        }
        if (repeat.Unit is not { } unit || !Enum.IsDefined(unit))
        {
            throw new InvalidInputException("repeat.unit", $"Choose the unit of the repeat: {string.Join(", ", Enum.GetNames<RepeatUnit>())}.");
        }
        var mode = repeat.Mode ?? RepeatMode.FromDueDate;
        if (!Enum.IsDefined(mode))
        {
            throw new InvalidInputException("repeat.mode", $"Choose the mode of the repeat: {string.Join(", ", Enum.GetNames<RepeatMode>())}.");
        }
        return new TaskRepeatDto(every, unit, mode);
    }

    /// <summary>
    /// Applies the details to a task. A new due date or a new repeat starts the schedule again at that day. The same
    /// due date and repeat keep the day of the schedule (for example 31 while the due date is Feb 28).
    /// </summary>
    public void ApplyTo(TaskItem task)
    {
        var sameSchedule = task.DueOn == DueOn && task.Repeat == Repeat;
        task.Title = Title;
        task.Notes = Notes;
        task.Tags = TagText.Store(Tags);
        task.SortOrder = SortOrder;
        task.RepeatEvery = Repeat?.Every;
        task.RepeatUnit = Repeat?.Unit;
        task.RepeatMode = Repeat?.Mode;
        task.RepeatDay = Repeat is null ? null : sameSchedule && task.RepeatDay is not null ? task.RepeatDay : DueOn?.Day;
        task.DueOn = DueOn;
    }
}
