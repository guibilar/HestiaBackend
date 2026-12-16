using Hestia.Modules.Finance.Application.Transfers;
using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Endpoints;

public static class TransferMapping
{
    public static UnmatchedTransfersReport ToOutput(this UnmatchedTransfers unmatched) => new()
    {
        WindowDays = unmatched.WindowDays,
        CheckedCount = unmatched.CheckedCount,
        Transfers = unmatched.Transfers
            .Select(u => new UnmatchedTransfer
            {
                Transaction = u.Transaction.ToOutput(),
                Recent = u.Recent,
                PossibleMatch = u.PossibleMatch?.ToOutput(),
            })
            .ToList(),
    };
}
