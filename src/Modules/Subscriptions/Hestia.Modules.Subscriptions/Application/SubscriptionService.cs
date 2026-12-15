using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Subscriptions.Contracts;
using Hestia.Modules.Subscriptions.Domain;
using Hestia.Modules.Subscriptions.Infrastructure;
using Hestia.Platform.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Subscriptions.Application;

/// <summary>One recurring payment with the decision of the user (null: New).</summary>
public sealed record SubscriptionEntry(string Id, string Key, RecurringPayment Payment, SubscriptionChoice? Choice)
{
    public SubscriptionDecision Decision => Choice?.Decision ?? SubscriptionDecision.New;

    public string Name => string.IsNullOrWhiteSpace(Choice?.Name) ? Payment.Name : Choice.Name;

    public bool Stopped => Payment.Status == RecurringStatus.Stopped;
}

/// <summary>
/// Joins the recurring payments of Finance (read through <see cref="IFinanceQueries"/>) with the decisions of the user.
/// </summary>
public sealed class SubscriptionService(IFinanceQueries finance, SubscriptionsDbContext db, TimeProvider time)
{
    public async Task<IReadOnlyList<SubscriptionEntry>> EntriesAsync(CancellationToken cancellationToken)
    {
        var report = await finance.GetRecurringAsync(cancellationToken);
        var payments = SubscriptionKeys.Of(report.Payments);
        var ids = payments.Select(p => p.Id).ToList();
        var choices = await db.Choices.AsNoTracking().Where(c => ids.Contains(c.PaymentId)).ToDictionaryAsync(c => c.PaymentId, cancellationToken);
        return payments.Select(p => new SubscriptionEntry(p.Id, p.Key, p.Payment, choices.GetValueOrDefault(p.Id))).ToList();
    }

    /// <summary>True when the user tracks at least one payment: without one, the Calendar needs no Finance read.</summary>
    public Task<bool> AnyTrackedAsync(CancellationToken cancellationToken) =>
        db.Choices.AnyAsync(c => c.Decision == SubscriptionDecision.Tracked, cancellationToken);

    public async Task<SubscriptionListDto> ListAsync(CancellationToken cancellationToken)
    {
        var entries = await EntriesAsync(cancellationToken);
        var items = entries
            .OrderBy(e => e.Decision switch { SubscriptionDecision.New => 0, SubscriptionDecision.Tracked => 1, _ => 2 })
            .ThenBy(e => e.Stopped)
            .ThenByDescending(e => e.Payment.YearlyCost)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(Dto)
            .ToList();
        var tracked = entries.Where(e => e.Decision == SubscriptionDecision.Tracked && !e.Stopped).ToList();
        return new SubscriptionListDto(items,
            decimal.Round(tracked.Sum(e => e.Payment.MonthlyCost), 2),
            decimal.Round(tracked.Sum(e => e.Payment.YearlyCost), 2),
            entries.Count(e => e.Decision == SubscriptionDecision.New && !e.Stopped));
    }

    public async Task<SubscriptionDto> SetAsync(string id, SubscriptionRequest request, CancellationToken cancellationToken)
    {
        Check(request);
        var entry = (await EntriesAsync(cancellationToken)).FirstOrDefault(e => e.Id == id)
            ?? throw new NotFoundException($"Recurring payment {id}");
        var now = time.GetUtcNow();
        var choice = await db.Choices.FirstOrDefaultAsync(c => c.PaymentId == id, cancellationToken);
        if (choice is null)
        {
            choice = new SubscriptionChoice { Id = Guid.NewGuid(), PaymentId = id, Key = entry.Key, CreatedAt = now };
            db.Choices.Add(choice);
        }
        choice.Decision = request.Decision;
        choice.Name = Trimmed(request.Name);
        choice.RemindDaysBefore = request.RemindDaysBefore;
        choice.Notes = Trimmed(request.Notes);
        choice.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return Dto(entry with { Choice = choice });
    }

    /// <summary>Removes the decision: the payment is New again. No error when there was none.</summary>
    public async Task ResetAsync(string id, CancellationToken cancellationToken)
    {
        if (!IsId(id))
        {
            throw new NotFoundException($"Recurring payment {id}");
        }
        if (await db.Choices.FirstOrDefaultAsync(c => c.PaymentId == id, cancellationToken) is { } choice)
        {
            db.Choices.Remove(choice);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public static SubscriptionDto Dto(SubscriptionEntry entry)
    {
        var p = entry.Payment;
        return new SubscriptionDto(entry.Id, p.Name, entry.Name, p.Cadence.ToString(), p.Amount, p.VariableAmount,
            DateOnly.FromDateTime(p.LastDate), DateOnly.FromDateTime(p.NextDate), p.MonthlyCost, p.YearlyCost, p.Status.ToString(),
            p.Category is { } category ? new SubscriptionCategoryDto(category.Id, category.Name, category.Color) : null,
            p.PriceChange is { } change ? new SubscriptionPriceChangeDto(change.From, change.To, DateOnly.FromDateTime(change.Since)) : null,
            entry.Decision, entry.Choice?.RemindDaysBefore, entry.Choice?.Notes);
    }

    private static void Check(SubscriptionRequest request)
    {
        if (request.Decision is not (SubscriptionDecision.Tracked or SubscriptionDecision.Ignored))
        {
            throw new InvalidInputException("decision", "Use Tracked or Ignored. To go back to New, use DELETE.");
        }
        if (request.Name?.Trim().Length > SubscriptionLimits.MaxNameLength)
        {
            throw new InvalidInputException("name", $"Use at most {SubscriptionLimits.MaxNameLength} characters.");
        }
        if (request.Notes?.Trim().Length > SubscriptionLimits.MaxNotesLength)
        {
            throw new InvalidInputException("notes", $"Use at most {SubscriptionLimits.MaxNotesLength} characters.");
        }
        if (request.RemindDaysBefore is < 0 or > SubscriptionLimits.MaxRemindDaysBefore)
        {
            throw new InvalidInputException("remindDaysBefore", $"Use 0 to {SubscriptionLimits.MaxRemindDaysBefore}, or null for no reminder.");
        }
    }

    private static bool IsId(string id) =>
        id.Length == SubscriptionChoice.PaymentIdLength && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
