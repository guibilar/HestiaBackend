namespace Hestia.Modules.Finance.Contracts;

public class ImportResultDto
{
    public int Read { get; set; }
    public int Added { get; set; }
    /// <summary>Rows already in the database from an earlier import.</summary>
    public int Skipped { get; set; }

    /// <summary>
    /// New rows that are the payment of a GIC with a cash account: Finance has its own rows for it, so these are stored
    /// hidden (they count in <see cref="Added"/>). Restore one to keep both.
    /// </summary>
    public int GicPayments { get; set; }

    /// <summary>The account's value at the end of the statement's period, when the statement gives it; it is saved as the account's balance that day.</summary>
    public decimal? Balance { get; set; }

    /// <summary>The day of <see cref="Balance"/>, at midnight UTC.</summary>
    public DateTime? BalanceDate { get; set; }
}
