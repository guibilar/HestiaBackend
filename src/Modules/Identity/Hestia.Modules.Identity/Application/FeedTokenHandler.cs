using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Hestia.Platform.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Identity.Application;

/// <summary>
/// The feed token (<c>Identity:FeedToken</c>): <c>?token=&lt;token&gt;</c> on an endpoint marked with
/// <see cref="FeedTokenAttribute"/>, for calendar apps that subscribe to <c>/api/calendar/feed.ics</c>. It signs in a
/// read-only user. On any other endpoint the handler does nothing, so the token cannot open the rest of the API.
/// Off until Identity:FeedToken is set.
/// </summary>
public class FeedTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IOptionsMonitor<IdentityModuleOptions> settings)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "FeedToken";
    public const string Username = "feed token";
    public const string UserId = "feed-token";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!HasFeedToken(Context))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var given = Request.Query[FeedTokenAttribute.QueryName].ToString();
        var expected = settings.CurrentValue.FeedToken;
        if (string.IsNullOrWhiteSpace(expected) || !SameToken(given.Trim(), expected.Trim()))
        {
            return Task.FromResult(AuthenticateResult.Fail("Unknown token."));
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, UserId),
            new Claim(ClaimTypes.Name, Username),
            new Claim(HestiaUser.ScopeClaim, HestiaUser.ReadOnlyScope)
        ], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    /// <summary>True for a GET to an endpoint marked with <see cref="FeedTokenAttribute"/>, with a token in the query.</summary>
    public static bool HasFeedToken(HttpContext context) =>
        HttpMethods.IsGet(context.Request.Method) &&
        context.GetEndpoint()?.Metadata.GetMetadata<FeedTokenAttribute>() is not null &&
        context.Request.Query.ContainsKey(FeedTokenAttribute.QueryName);

    // The hashes have the same length, so the comparison takes the same time for each guess.
    private static bool SameToken(string given, string expected) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}
