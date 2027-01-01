namespace Hestia.Platform.Exceptions;

/// <summary>
/// The check against lost edits: a client sends the <c>updatedAt</c> of the version that the person edited, as
/// <c>basedOn</c>. When another device changed the thing since then, the save is refused (409) and nothing is lost.
/// A request without <c>basedOn</c> is not checked: an older client, or the person chose to replace the other version.
/// </summary>
public static class EditConflict
{
    /// <exception cref="ConflictException">The thing changed after <paramref name="basedOn"/>.</exception>
    public static void ThrowIfChanged(DateTimeOffset? basedOn, DateTimeOffset updatedAt, string what)
    {
        // PostgreSQL keeps microseconds; an answer made before the row was read again has 100 ns.
        if (basedOn is { } read && (read - updatedAt).Duration() >= TimeSpan.FromMicroseconds(1))
        {
            throw new ConflictException($"The {what} was changed somewhere else after you opened it. Your changes are not saved.");
        }
    }
}
