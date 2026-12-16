using Microsoft.AspNetCore.Builder;

namespace Hestia.Platform.Auth;

/// <summary>
/// Marks a GET endpoint that a calendar app (or another feed reader) can read with the feed token in the query string:
/// <c>?token=&lt;Identity:FeedToken&gt;</c>. Such apps cannot send a cookie or an <c>Authorization</c> header. The feed
/// token signs in a read-only user, and only on endpoints with this mark: everywhere else it counts for nothing.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class FeedTokenAttribute : Attribute
{
    /// <summary>The name of the query parameter.</summary>
    public const string QueryName = "token";
}

public static class FeedTokenExtensions
{
    /// <summary>Lets the feed token read this endpoint (<see cref="FeedTokenAttribute"/>).</summary>
    public static TBuilder AllowFeedToken<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new FeedTokenAttribute());
}
