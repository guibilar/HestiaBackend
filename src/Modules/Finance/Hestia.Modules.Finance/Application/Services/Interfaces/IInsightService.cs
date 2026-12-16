using Hestia.Modules.Finance.Application.Transfers;
using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Application.Services.Interfaces;

public interface IInsightService
{
    /// <summary>Payments that come again and again (subscriptions, bills, rent), found in the last two years of spending.</summary>
    Task<RecurringReport> GetRecurringAsync(CancellationToken cancellationToken = default);

    /// <summary>The merchants whose spending is left in Other because no rule names them, most transactions first.</summary>
    Task<UncategorisedReport> GetUncategorisedAsync(CancellationToken cancellationToken = default);

    /// <summary>The transfers with no other side on another account (see <see cref="TransferMatcher"/>).</summary>
    /// <param name="includeChecked">Also the ones that the person marked as checked.</param>
    Task<UnmatchedTransfers> GetUnmatchedTransfersAsync(bool includeChecked, CancellationToken cancellationToken = default);
}
