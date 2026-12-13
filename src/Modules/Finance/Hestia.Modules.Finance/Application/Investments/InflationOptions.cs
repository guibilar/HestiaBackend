namespace Hestia.Modules.Finance.Application.Investments;

/// <summary><c>Finance:Inflation</c>: where the CPI comes from, and when it is read again.</summary>
public sealed class InflationOptions
{
    public const string SectionName = "Finance:Inflation";

    /// <summary>False: the host does not read the source by itself (a refresh from the API still reads it).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The Valet API of the Bank of Canada. The host must reach it (the network of a container may block it).</summary>
    public Uri BaseAddress { get; set; } = new("https://www.bankofcanada.ca/valet/");

    /// <summary>The total CPI of Canada, not seasonally adjusted (2002 = 100).</summary>
    public string Series { get; set; } = "V41690973";

    /// <summary>The first month to read. The series starts in 1995: older months are entered by hand.</summary>
    public DateOnly From { get; set; } = new(1995, 1, 1);

    /// <summary>After the host starts, the first read waits this long (the migrations run first).</summary>
    public TimeSpan FirstDelay { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>The time between reads. The CPI of a month comes out once, some weeks after the month.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromDays(1);

    /// <summary>After a read that failed, the next one waits this long.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The longest wait for the answer of the source.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>The last read of the source in this host: kept in memory, so the page can show it.</summary>
public sealed class InflationStatus
{
    /// <summary>One read at a time: two reads at once would add the same months twice.</summary>
    public SemaphoreSlim Lock { get; } = new(1, 1);

    public DateTimeOffset? LastRefresh { get; set; }
    public string? LastError { get; set; }
}
