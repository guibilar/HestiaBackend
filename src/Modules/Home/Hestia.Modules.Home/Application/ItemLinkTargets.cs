using Hestia.Modules.Documents.Contracts;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Home.Contracts;
using Hestia.Modules.Tasks.Contracts;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Home.Application;

/// <summary>
/// The things that an item can link to (<see cref="ItemLinkKinds"/>), and the check that one exists: a document through
/// <see cref="IDocumentQueries"/>, a task through <see cref="ITaskQueries"/>, and a finance transaction through
/// <see cref="IFinanceQueries"/> (D13). The module never reads the tables of another module or the
/// finance database.
/// </summary>
public sealed class ItemLinkTargets(IDocumentQueries documents, ITaskQueries tasks, IFinanceQueries finance)
{
    /// <summary>The kind and the id in their stored form. Does not check that the thing exists.</summary>
    /// <exception cref="InvalidInputException">An unknown kind, or an id that this kind cannot have.</exception>
    public static (string Kind, string TargetId) Normalize(string? kind, string? targetId)
    {
        var name = kind?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new InvalidInputException("kind", $"Choose what to link to: {string.Join(", ", ItemLinkKinds.All)}.");
        }
        var known = ItemLinkKinds.All.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidInputException("kind", $"\"{name}\" is not a link kind. Use one of: {string.Join(", ", ItemLinkKinds.All)}.");
        if (!Guid.TryParse(targetId?.Trim(), out var id) || id == Guid.Empty)
        {
            throw new InvalidInputException("targetId", known switch
            {
                ItemLinkKinds.DocumentsDocument => "A document id is a GUID.",
                ItemLinkKinds.TasksTask => "A task id is a GUID.",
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
        switch (linkKind)
        {
            case ItemLinkKinds.DocumentsDocument:
                if ((await documents.ListAsync([id], cancellationToken)).Count == 0)
                {
                    throw new InvalidInputException("targetId", "No document has this id.");
                }
                return (linkKind, target);
            case ItemLinkKinds.TasksTask:
                if (await tasks.FindAsync(id, cancellationToken) is null)
                {
                    throw new InvalidInputException("targetId", "No task has this id.");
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
