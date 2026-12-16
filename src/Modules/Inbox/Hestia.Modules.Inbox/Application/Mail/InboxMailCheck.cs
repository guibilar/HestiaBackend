using MimeKit;
using MimeKit.Cryptography;

namespace Hestia.Modules.Inbox.Application.Mail;

/// <summary>
/// The checks of an email before Hestia reads its body: an allowed sender, a sender that the mail server authenticated,
/// and a size that the host can read. Anyone can send to the mailbox and write any <c>From</c> address, so the address
/// alone proves nothing: the mail provider's <c>Authentication-Results</c> header must show that DMARC passed, or that
/// a DKIM signature of the sender's domain passed.
/// </summary>
public static class InboxMailCheck
{
    /// <summary>The sender of the email: the first <c>From</c> address, else the <c>Sender</c> address.</summary>
    public static MailboxAddress? SenderOf(HeaderList headers)
    {
        if (InternetAddressList.TryParse(headers[HeaderId.From] ?? string.Empty, out var from) && from.Mailboxes.FirstOrDefault() is { } first)
        {
            return first;
        }
        return MailboxAddress.TryParse(headers[HeaderId.Sender] ?? string.Empty, out var sender) ? sender : null;
    }

    /// <summary>
    /// Why Hestia does not take the email, or null when it does. <paramref name="size"/> is the size of the whole message
    /// in bytes (null when the server does not tell).
    /// </summary>
    public static string? Refusal(InboxMailOptions settings, HeaderList headers, long? size)
    {
        var address = SenderOf(headers)?.Address ?? string.Empty;
        if (!settings.Allows(address))
        {
            return "not an allowed sender";
        }
        if (size > settings.MaxMessageSize)
        {
            return $"larger than {settings.MaxMessageSizeMb} MB";
        }
        if (settings.RequireAuthentication && !IsAuthenticated(headers, address, settings.AuthenticationServer))
        {
            return "the mail server did not authenticate the sender (no DMARC or DKIM pass for its domain)";
        }
        return null;
    }

    /// <summary>
    /// True when the <c>Authentication-Results</c> header of the receiving mail server shows a DMARC pass for the domain
    /// of <paramref name="address"/>, or a DKIM pass for that domain (or a parent domain of it).
    /// </summary>
    /// <remarks>
    /// The receiving server adds its header on top of the others, so only the first one counts: a sender can write
    /// headers of its own further down. With <paramref name="server"/> (for example <c>mx.google.com</c>), only the first
    /// header of that server counts.
    /// </remarks>
    public static bool IsAuthenticated(HeaderList headers, string address, string? server)
    {
        var at = address.LastIndexOf('@');
        if (at < 0 || at == address.Length - 1)
        {
            return false;
        }
        var domain = address[(at + 1)..].Trim().TrimEnd('.').ToLowerInvariant();

        AuthenticationResults? results = null;
        foreach (var header in headers.Where(h => h.Id == HeaderId.AuthenticationResults))
        {
            if (!AuthenticationResults.TryParse(header.RawValue, out var parsed))
            {
                if (string.IsNullOrWhiteSpace(server))
                {
                    return false;
                }
                continue;
            }
            if (string.IsNullOrWhiteSpace(server) ||
                string.Equals(parsed.AuthenticationServiceIdentifier, server.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                results = parsed;
                break;
            }
        }
        if (results is null)
        {
            return false;
        }

        foreach (var result in results.Results.Where(r => string.Equals(r.Result, "pass", StringComparison.OrdinalIgnoreCase)))
        {
            if (string.Equals(result.Method, "dmarc", StringComparison.OrdinalIgnoreCase))
            {
                // header.from is the domain that DMARC checked: it must be the sender's.
                var from = Property(result, "header", "from");
                if (from is null || SameDomain(from, domain))
                {
                    return true;
                }
            }
            else if (string.Equals(result.Method, "dkim", StringComparison.OrdinalIgnoreCase))
            {
                // The signing domain (header.d, or the domain of header.i) is the sender's, or a parent of it (relaxed
                // alignment, as DMARC does).
                var signer = Property(result, "header", "d") ?? DomainOf(Property(result, "header", "i"));
                if (signer is not null && (SameDomain(signer, domain) || domain.EndsWith("." + Normal(signer), StringComparison.Ordinal)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string? Property(AuthenticationMethodResult result, string type, string name) =>
        result.Properties.FirstOrDefault(p =>
            string.Equals(p.PropertyType, type, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Property, name, StringComparison.OrdinalIgnoreCase))?.Value;

    private static string? DomainOf(string? identity) =>
        identity is null ? null : identity.LastIndexOf('@') is var at and >= 0 ? identity[(at + 1)..] : identity;

    private static string Normal(string domain) => domain.Trim().TrimEnd('.').ToLowerInvariant();

    private static bool SameDomain(string a, string b) => Normal(a) == Normal(b);
}
