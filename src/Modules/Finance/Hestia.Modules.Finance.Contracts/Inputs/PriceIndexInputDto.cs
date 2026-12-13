using System.ComponentModel.DataAnnotations;

namespace Hestia.Modules.Finance.Contracts;

/// <summary>The CPI of a month that the Bank of Canada has not published (2002 = 100, for example 170.4).</summary>
public class PriceIndexInputDto
{
    [Required, Range(typeof(decimal), "1", "10000")]
    public decimal? Value { get; set; }
}
