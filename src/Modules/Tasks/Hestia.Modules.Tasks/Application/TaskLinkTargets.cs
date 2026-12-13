using Hestia.Modules.Documents.Contracts;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Home.Contracts;
using Hestia.Modules.People.Contracts;
using Hestia.Modules.Tasks.Contracts;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Tasks.Application;

/// <summary>
/// The things that a task can link to (<see cref="TaskLinkKinds"/>), and the check that one exists: a document through
/// <see cref="IDocumentQueries"/>, a home item through <see cref="IHomeQueries"/> (T22), a person through
/// <see cref="IPeopleQueries"/> (T93), a finance transaction or a GIC through
/// <see cref="IFinanceQueries"/> (D13). The module never reads the tables of another module or the
/// finance database.
/// </summary>
public sealed class TaskLinkTargets(IDocumentQueries documents, IHomeQueries home, IPeopleQueries people, IFinanceQueries finance)
{
    /// <summary>The kind in its stored form.</summary>
    /// <exception cref="InvalidInputException">An unknown kind.</exception>
    public static string NormalizeKind(string? kind)
    {
        var name = kind?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new InvalidInputException("kind", $"Choose what to link to: {string.Join(", ", TaskLinkKinds.All)}.");
        }
        return TaskLinkKinds.All.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidInputException("kind", $"\"{name}\" is not a link kind. Use one of: {string.Join(", ", TaskLinkKinds.All)}.");
    }

    /// <summary>The kind and the id in their stored form. Does not check that the thing exists.</summary>
    /// <exception cref="InvalidInputException">An unknown kind, or an id that this kind cannot have.</exception>
    public static (string Kind, string TargetId) Normalize(string? kind, string? targetId)
    {
        var known = NormalizeKind(kind);
        if (!Guid.TryParse(targetId?.Trim(), out var id) || id == Guid.Empty)
        {
            throw new InvalidInputException("targetId", known switch
            {
                TaskLinkKinds.DocumentsDocument => "A document id is a GUID.",
                TaskLinkKinds.HomeItem => "A home item id is a GUID.",
                TaskLinkKinds.PeoplePerson => "A person id is a GUID.",
                TaskLinkKinds.MoneyGic => "A GIC id is a GUID.",
                _ => "A finance transaction id is a GUID."
            });
        }
        return (known, id.ToString("D"));
    }

    /// <summary>The kind and the id in their stored form, after a check that the thing exists.</summary>
    /// <exception cref="InvalidInputException">An unknown kind or id, or no such thing.</exception>
    public async Task<(string Kind, string TargetId)> CheckAsync(string? kind, string? targetId, CancellationToken cancellationToken)
    {
        var (linkKind, target) = Normalize(kind, targetId);
        var id = Guid.Parse(target);
        if (linkKind == TaskLinkKinds.DocumentsDocument)
        {
            if ((await documents.ListAsync([id], cancellationToken)).Count == 0)
            {
                throw new InvalidInputException("targetId", "No document has this id.");
            }
            return (linkKind, target);
        }
        if (linkKind == TaskLinkKinds.HomeItem)
        {
            if (await home.FindItemAsync(id, cancellationToken) is null)
            {
                throw new InvalidInputException("targetId", "No home item has this id.");
            }
            return (linkKind, target);
        }
        if (linkKind == TaskLinkKinds.PeoplePerson)
        {
            if (await people.FindPersonAsync(id, cancellationToken) is null)
            {
                throw new InvalidInputException("targetId", "No person has this id.");
            }
            return (linkKind, target);
        }

        if (linkKind == TaskLinkKinds.MoneyGic)
        {
            if (!await finance.GicExistsAsync(id, cancellationToken))
            {
                throw new InvalidInputException("targetId", "Finance has no GIC with this id.");
            }
            return (linkKind, target);
        }

        // Only a visible (not deleted) transaction counts (D13).
        if (!await finance.TransactionExistsAsync(id, cancellationToken))
        {
            throw new InvalidInputException("targetId", "Finance has no transaction with this id.");
        }
        return (linkKind, target);
    }
}
