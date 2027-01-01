using System.Text.RegularExpressions;
using Hestia.Platform.Exceptions;

namespace Hestia.Platform.Text;

/// <summary>
/// The tags of a document, an item, or a task, and the groups of a person. They are stored in one text column as <c>|tag1|tag2|</c>, so a filter by
/// tag is a text search for <c>|tag|</c>, and the full-text index can read them (a PostgreSQL array cannot go into a
/// generated column).
/// </summary>
public static partial class TagText
{
    public const int MaxTags = 20;
    public const int MaxTagLength = 50;
    public const char Separator = '|';

    /// <summary>The longest stored value: 20 tags of 50 characters, each after a separator, and the last separator.</summary>
    public const int MaxStoredLength = MaxTags * (MaxTagLength + 1) + 1;

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>One line of text: trimmed, with single spaces.</summary>
    public static string OneLine(string value) => Spaces().Replace(value.Trim(), " ");

    /// <summary>
    /// The tags as the user gave them, cleaned: each value can hold several tags with commas between them. A tag is
    /// trimmed, in lower case, with single spaces. Empty tags and repeats are left out.
    /// </summary>
    /// <param name="values">The tags from the request.</param>
    /// <param name="owner">The start of the error for too many tags, for example "A task can have".</param>
    /// <param name="field">The request field, also the name of many of them: <c>tags</c> or <c>groups</c>.</param>
    /// <param name="name">The name of one of them: <c>tag</c> or <c>group</c>.</param>
    /// <exception cref="InvalidInputException">A tag is too long or has a "|", or there are too many tags.</exception>
    public static List<string> Normalize(IEnumerable<string?>? values, string owner, string field = "tags", string name = "tag")
    {
        var tags = new List<string>();
        foreach (var value in values ?? [])
        {
            foreach (var part in (value ?? string.Empty).Split(','))
            {
                var tag = OneLine(part).ToLowerInvariant();
                if (tag.Length == 0 || tags.Contains(tag))
                {
                    continue;
                }
                if (tag.Contains(Separator))
                {
                    throw new InvalidInputException(field, $"A {name} cannot have the character \"{Separator}\".");
                }
                if (tag.Length > MaxTagLength)
                {
                    throw new InvalidInputException(field, $"A {name} can have at most {MaxTagLength} characters.");
                }
                tags.Add(tag);
            }
        }
        if (tags.Count > MaxTags)
        {
            throw new InvalidInputException(field, $"{owner} at most {MaxTags} {field}.");
        }
        return tags;
    }

    public static string Store(IReadOnlyCollection<string> tags) =>
        tags.Count == 0 ? string.Empty : $"{Separator}{string.Join(Separator, tags)}{Separator}";

    public static List<string> Read(string stored) =>
        stored.Split(Separator, StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>The text to search for in the stored value, to find one tag.</summary>
    public static string Pattern(string tag) => $"{Separator}{tag}{Separator}";
}
