using System.Text.RegularExpressions;
using Hestia.Modules.Alerts.Contracts;

namespace Hestia.Modules.Alerts.Application.Push;

/// <summary>
/// Push notifications of new alerts to a phone through <see href="https://ntfy.sh">ntfy</see> (section
/// <c>Alerts:Push</c>). Off until <see cref="Enabled"/> is true. Use a server of your own (on the tailnet) where you can:
/// a public server sees each text.
/// </summary>
public sealed partial class PushOptions
{
    public const string SectionName = "Alerts:Push";

    public bool Enabled { get; set; }

    /// <summary>The ntfy server, for example <c>https://ntfy.example.ts.net</c> (or <c>https://ntfy.sh</c>).</summary>
    public string? Server { get; set; }

    /// <summary>The topic that the phone subscribes to. On a public server, a long name that nobody can guess.</summary>
    public string? Topic { get; set; }

    /// <summary>An access token of the ntfy server (sent as a bearer token), or empty for an open topic.</summary>
    public string? Token { get; set; }

    /// <summary>The least severe alert that is sent: <c>Warning</c> (the default) or <c>Bad</c>; <c>Neutral</c> sends all.</summary>
    public AlertSeverity MinSeverity { get; set; } = AlertSeverity.Warning;

    /// <summary>False (the default): an amount of money shows as "•••", so the text on a lock screen tells no amounts.</summary>
    public bool ShowAmounts { get; set; }

    /// <summary>The address of the web app, for example <c>https://hestia.example.ts.net</c>: a tap opens the alert's page. Empty: no link.</summary>
    public string? AppUrl { get; set; }

    /// <summary>How often the host looks for alerts to send.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>An alert raised longer ago is not sent (for example the open alerts when push is turned on).</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(1);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex TopicName();

    public bool IsValid() =>
        !Enabled || (IsWebAddress(Server) && Topic is not null && TopicName().IsMatch(Topic) &&
            (string.IsNullOrWhiteSpace(AppUrl) || IsWebAddress(AppUrl)) &&
            Interval > TimeSpan.Zero && Interval <= TimeSpan.FromDays(1) && MaxAge > TimeSpan.Zero);

    private static bool IsWebAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";

    public const string ValidationMessage =
        "Alerts:Push: with Enabled=true, set Server to the http(s) address of the ntfy server, and Topic (1 to 64 letters, " +
        "digits, - or _). AppUrl is empty or an http(s) address; Interval is from 1 second to 1 day; MaxAge is more than zero.";

    /// <summary>True when an alert of this severity is sent.</summary>
    public bool Sends(AlertSeverity severity) => Rank(severity) >= Rank(MinSeverity);

    /// <summary>The severities that are sent.</summary>
    public IReadOnlyList<AlertSeverity> SentSeverities => Enum.GetValues<AlertSeverity>().Where(Sends).ToList();

    private static int Rank(AlertSeverity severity) => severity switch
    {
        AlertSeverity.Bad => 2,
        AlertSeverity.Warning => 1,
        _ => 0
    };
}
