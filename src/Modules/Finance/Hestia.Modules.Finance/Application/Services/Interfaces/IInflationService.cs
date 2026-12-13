using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Application.Services.Interfaces;

public interface IInflationService
{
    /// <summary>The CPI months, newest first, with the last read of the source.</summary>
    Task<InflationReport> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the source and stores its months: a value of the source replaces a value that the user entered. A failure
    /// is in <see cref="InflationReport.LastError"/>; the stored months stay.
    /// </summary>
    Task<InflationReport> RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>Enters the CPI of a month that the source has not published: from 1900 to this month.</summary>
    /// <exception cref="ConflictException">The source published the month.</exception>
    Task<PriceIndexMonth> SetAsync(DateOnly month, PriceIndexInputDto input, CancellationToken cancellationToken = default);

    /// <summary>Deletes a value that the user entered.</summary>
    /// <exception cref="ConflictException">The value comes from the source.</exception>
    /// <exception cref="NotFoundException">The month has no value.</exception>
    Task RemoveAsync(DateOnly month, CancellationToken cancellationToken = default);
}
