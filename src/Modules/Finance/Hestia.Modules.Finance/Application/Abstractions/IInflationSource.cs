namespace Hestia.Modules.Finance.Application.Abstractions;

/// <summary>Where the CPI of Canada comes from: the Valet API of the Bank of Canada.</summary>
public interface IInflationSource
{
    /// <summary>The name of the source, for the user: "Bank of Canada".</summary>
    string Name { get; }

    /// <summary>The series of the source.</summary>
    string Series { get; }

    /// <summary>The CPI of each month from <paramref name="from"/> on (first day of the month, index).</summary>
    /// <exception cref="InflationSourceException">The source did not answer, or not with values.</exception>
    Task<IReadOnlyList<(DateOnly Month, decimal Value)>> GetMonthsAsync(DateOnly from, CancellationToken cancellationToken = default);
}

/// <summary>The source of the CPI failed. The message is for the user.</summary>
public class InflationSourceException(string message, Exception? inner = null) : Exception(message, inner);
