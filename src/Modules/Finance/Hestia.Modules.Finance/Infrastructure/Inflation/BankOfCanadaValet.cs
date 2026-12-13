using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Investments;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Finance.Infrastructure.Inflation;

/// <summary>
/// The CPI from the Valet API of the Bank of Canada: <c>GET {BaseAddress}observations/{Series}/json?start_date=...</c>.
/// The answer has <c>observations</c>, each with the day <c>d</c> (the first of the month) and <c>{Series}.v</c>, the
/// value as text.
/// </summary>
public sealed class BankOfCanadaValet(HttpClient http, IOptions<InflationOptions> options) : IInflationSource
{
    public string Name => "Bank of Canada";

    public string Series => options.Value.Series;

    public async Task<IReadOnlyList<(DateOnly Month, decimal Value)>> GetMonthsAsync(DateOnly from, CancellationToken cancellationToken = default)
    {
        var url = $"observations/{Uri.EscapeDataString(Series)}/json?start_date={from:yyyy-MM-dd}";
        JsonDocument document;
        try
        {
            using var response = await http.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new InflationSourceException($"The Bank of Canada answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            }
            document = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken)
                       ?? throw new InflationSourceException("The Bank of Canada sent no values.");
        }
        catch (HttpRequestException exception)
        {
            throw new InflationSourceException("The Bank of Canada did not answer.", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InflationSourceException("The Bank of Canada did not answer in time.", exception);
        }
        catch (JsonException exception)
        {
            throw new InflationSourceException("The answer of the Bank of Canada is not JSON.", exception);
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("observations", out var observations) || observations.ValueKind != JsonValueKind.Array)
            {
                throw new InflationSourceException("The answer of the Bank of Canada has no observations.");
            }
            var months = new List<(DateOnly Month, decimal Value)>();
            foreach (var observation in observations.EnumerateArray())
            {
                // A month without a value is left out; it is not an error.
                if (observation.TryGetProperty("d", out var day)
                    && DateOnly.TryParseExact(day.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    && observation.TryGetProperty(Series, out var series)
                    && series.TryGetProperty("v", out var text)
                    && text.ValueKind == JsonValueKind.String
                    && decimal.TryParse(text.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                    && value > 0m)
                {
                    months.Add((new DateOnly(date.Year, date.Month, 1), value));
                }
            }
            return months;
        }
    }
}
