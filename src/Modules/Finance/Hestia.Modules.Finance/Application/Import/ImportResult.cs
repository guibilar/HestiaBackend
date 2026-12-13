namespace Hestia.Modules.Finance.Application.Import;

/// <param name="Balance">The account's value the statement gave, now recorded as its balance that day.</param>
/// <param name="GicPayments">New rows that are the payment of a GIC: stored hidden, as the GIC has its own rows.</param>
public record ImportResult(int Read, int Added, int Skipped, StatementBalance? Balance = null, int GicPayments = 0);
