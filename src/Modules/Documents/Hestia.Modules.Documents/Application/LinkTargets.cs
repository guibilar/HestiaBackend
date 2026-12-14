using Hestia.Modules.Documents.Contracts;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Home.Contracts;
using Hestia.Modules.People.Contracts;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Documents.Application;

/// <summary>
/// The things that a document can link to (<see cref="DocumentLinkKinds"/>), and the check that one exists: a finance
/// transaction or a GIC through <see cref="IFinanceQueries"/> (D13), and a home item through
/// <see cref="IHomeQueries"/> (T22), and a person through <see cref="IPeopleQueries"/> (T93). The module never reads the finance database or the tables of another module.
/// </summary>
public sealed class LinkTargets(IFinanceQueries finance, IHomeQueries home, IPeopleQueries people)
{
    /// <summary>The kind and the id in their stored form. Does not check that the thing exists.</summary>
    /// <exception cref="InvalidInputException">An unknown kind, or an id that this kind cannot have.</exception>
    public static (string Kind, string TargetId) Normalize(string? kind, string? targetId)
    {
        var name = kind?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new InvalidInputException("kind", $"Choose what to link to: {string.Join(", ", DocumentLinkKinds.All)}.");
        }
        var known = DocumentLinkKinds.All.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidInputException("kind", $"\"{name}\" is not a link kind. Use one of: {string.Join(", ", DocumentLinkKinds.All)}.");
        if (!Guid.TryParse(targetId?.Trim(), out var id) || id == Guid.Empty)
        {
            throw new InvalidInputException("targetId", known switch
            {
                DocumentLinkKinds.HomeItem => "A home item id is a GUID.",
                DocumentLinkKinds.PeoplePerson => "A person id is a GUID.",
                DocumentLinkKinds.MoneyGic => "A GIC id is a GUID.",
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
        if (linkKind == DocumentLinkKinds.HomeItem)
        {
            if (await home.FindItemAsync(Guid.Parse(target), cancellationToken) is null)
            {
                throw new InvalidInputException("targetId", "No home item has this id.");
            }
            return (linkKind, target);
        }
        if (linkKind == DocumentLinkKinds.PeoplePerson)
        {
            if (await people.FindPersonAsync(Guid.Parse(target), cancellationToken) is null)
            {
                throw new InvalidInputException("targetId", "No person has this id.");
            }
            return (linkKind, target);
        }
        if (linkKind == DocumentLinkKinds.MoneyGic)
        {
            if (!await finance.GicExistsAsync(Guid.Parse(target), cancellationToken))
            {
                throw new InvalidInputException("targetId", "Finance has no GIC with this id.");
            }
            return (linkKind, target);
        }

        // Only a visible (not deleted) transaction counts (D13).
        if (!await finance.TransactionExistsAsync(Guid.Parse(target), cancellationToken))
        {
            throw new InvalidInputException("targetId", "Finance has no transaction with this id.");
        }
        return (linkKind, target);
    }
}
