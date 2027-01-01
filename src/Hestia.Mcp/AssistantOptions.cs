namespace Hestia.Mcp;

/// <summary>The settings of the tool server. A missing or wrong one stops the process at start.</summary>
public sealed record AssistantOptions(Uri HestiaUrl, string ReadOnlyToken, TimeZoneInfo TimeZone, string AccessToken)
{
    public const int MinTokenLength = 32;

    public static AssistantOptions Read(IConfiguration configuration)
    {
        if (!Uri.TryCreate(configuration["Hestia:Url"], UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("Hestia:Url must be the http(s) address of Hestia.Api.");
        }
        var readOnlyToken = Token(configuration, "Hestia:ReadOnlyToken");
        var accessToken = Token(configuration, "Mcp:Token");
        if (readOnlyToken == accessToken)
        {
            // The chat client keeps Mcp:Token. It must not open the whole Hestia API too.
            throw new InvalidOperationException("Mcp:Token must not be the same as Hestia:ReadOnlyToken.");
        }
        var zone = configuration["Hestia:TimeZone"];
        if (string.IsNullOrWhiteSpace(zone) || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var timeZone))
        {
            throw new InvalidOperationException($"Hestia:TimeZone '{zone}' is not a known time zone.");
        }
        return new AssistantOptions(url, readOnlyToken, timeZone, accessToken);
    }

    private static string Token(IConfiguration configuration, string key) =>
        configuration[key] is { Length: >= MinTokenLength } token
            ? token
            : throw new InvalidOperationException($"{key} must have {MinTokenLength} characters or more.");
}
