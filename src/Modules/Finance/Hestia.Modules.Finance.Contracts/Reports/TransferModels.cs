namespace Hestia.Modules.Finance.Contracts;

/// <summary>
/// Transfers with no other side: no row of the same amount, in the other direction, on another account, within
/// <see cref="WindowDays"/> days. A statement that isn't imported yet, a row that is no transfer, or money to an
/// account that Hestia doesn't track.
/// </summary>
public class UnmatchedTransfersReport
{
    /// <summary>How many days apart the two sides of a transfer can be.</summary>
    public int WindowDays { get; set; }

    /// <summary>Newest first.</summary>
    public List<UnmatchedTransfer> Transfers { get; set; } = [];

    /// <summary>How many unmatched transfers the person marked as checked; left out of the list unless asked for.</summary>
    public int CheckedCount { get; set; }
}

public class UnmatchedTransfer
{
    public required TransactionOutputDto Transaction { get; set; }

    /// <summary>Within the last <see cref="UnmatchedTransfersReport.WindowDays"/> days: the other side can still arrive.</summary>
    public bool Recent { get; set; }

    /// <summary>
    /// A row that could be the other side but isn't counted as a transfer (a card payment counted as spending, say):
    /// the same amount, in the other direction, on another account, within the window. Null when there is none.
    /// </summary>
    public TransactionOutputDto? PossibleMatch { get; set; }
}
