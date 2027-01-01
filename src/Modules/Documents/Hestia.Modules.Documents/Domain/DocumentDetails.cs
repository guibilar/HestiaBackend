using System.Globalization;
using Hestia.Modules.Documents.Contracts;
using Hestia.Platform.Exceptions;
using Hestia.Platform.Text;

namespace Hestia.Modules.Documents.Domain;

/// <summary>The details of a document that the user sets: checked and cleaned for an upload and for a change.</summary>
public sealed record DocumentDetails(
    string Title,
    DocumentKind Kind,
    List<string> Tags,
    DateOnly? IssuedOn,
    DateOnly? ExpiresOn,
    string? Notes)
{
    /// <summary>The tags, cleaned (<see cref="TagText.Normalize"/>).</summary>
    public static List<string> CleanTags(IEnumerable<string?>? tags) => TagText.Normalize(tags, "A document can have");

    /// <exception cref="InvalidInputException">A value cannot be used.</exception>
    public static DocumentDetails Create(string? title, DocumentKind? kind, IEnumerable<string?>? tags, DateOnly? issuedOn,
        DateOnly? expiresOn, string? notes)
    {
        var cleanTitle = title?.Trim() ?? string.Empty;
        if (cleanTitle.Length == 0)
        {
            throw new InvalidInputException("title", "Enter a title.");
        }
        if (cleanTitle.Length > Document.MaxTitleLength)
        {
            throw new InvalidInputException("title", $"The title can have at most {Document.MaxTitleLength} characters.");
        }
        if (kind is not { } documentKind || !Enum.IsDefined(documentKind))
        {
            throw new InvalidInputException("kind", $"Choose the kind of document: {string.Join(", ", Enum.GetNames<DocumentKind>())}.");
        }
        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (cleanNotes?.Length > Document.MaxNotesLength)
        {
            throw new InvalidInputException("notes", $"The notes can have at most {Document.MaxNotesLength} characters.");
        }
        if (issuedOn is { } issued && expiresOn is { } expires && expires < issued)
        {
            throw new InvalidInputException("expiresOn", "The expiry date must be on or after the issue date.");
        }
        return new DocumentDetails(cleanTitle, documentKind, CleanTags(tags), issuedOn, expiresOn, cleanNotes);
    }

    /// <summary>A kind from text (an upload form or a query string), in any letter case. Numbers are not kinds.</summary>
    /// <exception cref="InvalidInputException">The text is not a kind.</exception>
    public static DocumentKind? ParseKind(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var text = value.Trim();
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) &&
            Enum.TryParse<DocumentKind>(text, ignoreCase: true, out var kind) && Enum.IsDefined(kind))
        {
            return kind;
        }
        throw new InvalidInputException(field, $"\"{text}\" is not a kind of document. Use one of: {string.Join(", ", Enum.GetNames<DocumentKind>())}.");
    }

    /// <summary>A day from text, as <c>yyyy-MM-dd</c>.</summary>
    /// <exception cref="InvalidInputException">The text is not a day in this format.</exception>
    public static DateOnly? ParseDay(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return day;
        }
        throw new InvalidInputException(field, $"\"{value.Trim()}\" is not a day. Use the format yyyy-MM-dd, for example 2026-10-13.");
    }

    /// <summary>Applies the details to a document.</summary>
    public void ApplyTo(Document document)
    {
        document.Title = Title;
        document.Kind = Kind;
        document.Tags = TagText.Store(Tags);
        document.IssuedOn = IssuedOn;
        document.ExpiresOn = ExpiresOn;
        document.Notes = Notes;
    }
}
