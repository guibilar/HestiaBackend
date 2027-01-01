using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Hestia.Mcp;

/// <summary>
/// Reads the Hestia API with the read-only token. It can send only a GET, or a POST to one of the
/// <see cref="ReadQueries"/>; Hestia itself refuses every change with that token too.
/// </summary>
public sealed class HestiaClient(HttpClient http, AssistantOptions options, TimeProvider time, ILogger<HestiaClient> logger)
{
    public const string TransactionFilter = "api/Transaction/Filter";
    public const string TransactionBreakdown = "api/Reports/breakdown";
    public const string BudgetFilter = "api/Budget/Filter";

    /// <summary>The POST endpoints that only read.</summary>
    private static readonly HashSet<string> ReadQueries = [TransactionFilter, TransactionBreakdown, BudgetFilter];

    /// <summary>Today, in the time zone of Hestia.</summary>
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), options.TimeZone).DateTime);

    /// <summary>A GET. The query leaves out the parameters without a value.</summary>
    public Task<JsonNode?> GetAsync(string path, CancellationToken cancellationToken, params (string Name, object? Value)[] query)
    {
        var parameters = query
            .Select(parameter => (parameter.Name, Value: Text(parameter.Value)))
            .Where(parameter => !string.IsNullOrWhiteSpace(parameter.Value))
            .Select(parameter => $"{parameter.Name}={Uri.EscapeDataString(parameter.Value!)}")
            .ToList();
        return SendAsync(new HttpRequestMessage(HttpMethod.Get, parameters.Count == 0 ? path : $"{path}?{string.Join('&', parameters)}"),
            cancellationToken);
    }

    /// <summary>A POST that only reads.</summary>
    public Task<JsonNode?> QueryAsync(string path, object body, CancellationToken cancellationToken) =>
        ReadQueries.Contains(path)
            ? SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) }, cancellationToken)
            : throw new ArgumentException($"{path} is not a read-only query.", nameof(path));

    private static string? Text(object? value) => value switch
    {
        null => null,
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    // The messages of McpException go to the model, so they say what it can do about the problem.
    private async Task<JsonNode?> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        {
            try
            {
                using var response = await http.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
                }
                // The path only: the query can hold private words.
                logger.LogWarning("Hestia answered {Status} to {Method} {Path}", (int)response.StatusCode, request.Method,
                    request.RequestUri?.OriginalString.Split('?')[0]);
                throw new McpException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                        "Hestia refused the read-only token of the tool server. The user must check HESTIA_READONLY_TOKEN.",
                    HttpStatusCode.NotFound => "Hestia has nothing with that id or day. Use search to find the right id.",
                    HttpStatusCode.BadRequest => $"Hestia refused the request: {await ProblemAsync(response, cancellationToken)}",
                    _ => $"Hestia failed with status {(int)response.StatusCode}. Tell the user that this data is not available now."
                });
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException
                || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.LogWarning(exception, "Hestia did not give a usable answer");
                throw new McpException("Hestia does not answer. Tell the user that this data is not available now.");
            }
        }
    }

    private static async Task<string> ProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken) as JsonObject;
            return (problem?["errors"] ?? problem?["detail"] ?? problem?["title"])?.ToJsonString() ?? "no reason given";
        }
        catch (JsonException)
        {
            return "no reason given";
        }
    }
}
