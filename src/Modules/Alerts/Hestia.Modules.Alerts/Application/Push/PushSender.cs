using System.Net.Http.Headers;
using System.Text;
using Hestia.Modules.Alerts.Contracts;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Alerts.Application.Push;

/// <summary>One push notification.</summary>
/// <param name="Link">A web address that a tap opens, or null.</param>
public sealed record PushMessage(string Title, string Text, AlertSeverity Severity, string? Link);

/// <summary>Sends push notifications. Tests replace it.</summary>
public interface IPushSender
{
    /// <exception cref="HttpRequestException">The server refused the message or cannot be reached.</exception>
    Task SendAsync(PushMessage message, CancellationToken cancellationToken);
}

/// <summary>Sends to an ntfy server: <c>POST {Server}/{Topic}</c>, the text as the body, the rest in headers.</summary>
public sealed class NtfyPushSender(HttpClient http, IOptionsMonitor<PushOptions> options) : IPushSender
{
    public async Task SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{settings.Server!.TrimEnd('/')}/{settings.Topic}")
        {
            Content = new StringContent(message.Text, Encoding.UTF8, "text/plain")
        };
        // Header values must be ASCII: ntfy reads RFC 2047 encoded words for other text.
        request.Headers.TryAddWithoutValidation("Title", Encoded(message.Title));
        request.Headers.TryAddWithoutValidation("Priority", message.Severity == AlertSeverity.Bad ? "high" : "default");
        request.Headers.TryAddWithoutValidation("Tags", message.Severity == AlertSeverity.Bad ? "rotating_light" : "warning");
        if (message.Link is not null)
        {
            request.Headers.TryAddWithoutValidation("Click", message.Link);
        }
        if (!string.IsNullOrWhiteSpace(settings.Token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Token.Trim());
        }
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>The text as it is when it is plain ASCII, else as an RFC 2047 encoded word (UTF-8, base64).</summary>
    public static string Encoded(string text) =>
        text.All(c => c is >= ' ' and < '\x7f') ? text : $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(text))}?=";
}
